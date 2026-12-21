# OpenCity Unity vertical slice plan

Date: 2026-12-09. **Revised 2026-12-09 to the owner's choices** (URP, browser parity first, public `kblood/OpenCityUnity`, slots on C:, kits in GameSystems `unity/`, Mote/Vireo/Halden cars). Status: U0 and U1 closed on 2026-12-10 (§6.1, §6.2); U2 is running. **Revised 2026-12-10 for the owner's all-in decision** (§1, §4.4, §6).
Effort is given in parallel AI-agent lane wall-clock (lane-days), not human engineer time.

Sources: three scout reports (tech, port, workflow), the owner decisions of 2026-12-09, and Unity 6.3 docs (URP asset reference, "New in Unity 6.3"). The scouts did not open the Unity editor, run GPU jobs or edit any repo.
Note: `docs/reviews/2026-12-09-engine-choice.md` is missing from the local OpenCity checkout, and that checkout is 376 commits behind `origin/master`. The port scout read the file contents from `origin/master`.

---

## 1. Decision recap

On 2026-12-09 the owner decided that OpenCity gets a desktop client in Unity 6000.3.27f1 (6.3 LTS, installed at `C:\Program Files\Unity\Hub\Editor\6000.3.27f1`, active licence on this PC), on **URP**. The long-term target is hyper-realism with real building sizes and real scale; Unreal was rejected only because it is too heavy for AI agents to work with. That decision is final, and this plan does not reopen it.

**The first goal is parity with what works in the browser build:** the city at real scale, walking, driving, traffic, crowd, day/night with a realtime sun and moon plus shadows, sky, street and car lights, and rain. Baked GI, APV lighting scenarios, SSGI, ray tracing and the path tracer are not in the slice; GI is a later goal (section 9).

The city is exported from the JS generator (one source of truth), not ported. Until 2026-12-10 the browser build (three.js on GameSystems) was also the place to test ideas; its role since then is set by the all-in decision below.

**2026-12-10: all in on Unity.** The owner's final decision: OpenCity goes all in on the Unity client.
- The browser build is **maintenance-only**: no new features. OpenCity `master` stays the source of truth for the goldens, the city export and the parity checks.
- Scope is unchanged: parity with the browser build first (§7), then beyond it.
- Pace: **3 editor slots** (§4.4). U2 is split into U2a (kit) and U2b (facade shaders) and U7 into U7a (player locomotion, starts now) and U7b (crowd), and the engine-free cores of traffic (U6-core) and missions (U8-core) start early through `dotnet test` (§6).
- A **cover system** (the player and police/criminal NPCs taking cover behind boxes, walls and cars) is Unity-only: GameSystems package `com.gamesystems.cover`, designed in OpenCity `docs/COVER_PLAN.md`. Its engine-free core (lane CV) starts now; its Unity integration (CV-U) comes after U7a and U7b. COVER_PLAN's 14 owner questions are still open, so CV builds only the parts that do not depend on them (§6, "Cover and the open questions").

---

## 2. Slice scope

### 2.1 Content

| Item | Detail |
|---|---|
| Area | Ledger Heights, the downtown quadrant of the real-scale core: 592 x 500 m, 90 x 120 m blocks, 18.9 m downtown street right-of-way (ROW) |
| Roads | Both 30.3 m arterials along its edges (2+2 lanes of 3.35 m, 4.9 m median) and the crossing at the origin |
| Buildings | About 30 to 40 tower sites on 30 x 45 m lots, 6 to 40 storeys of 3.9 m over a 5.5 m lobby, with podium retail. All are tier C (no interiors, no doors) |
| Horizon | The other three quadrants and the W0 sections appear as far-field massing and impostors only |
| Cars | Mote hatch, Vireo coupe and Halden SUV, for both the player and traffic, in the 8 catalog paints. The Aster sedan is being removed and is never used |
| People | One preset player look (MPFB base body, CC0). The crowd uses the same base with catalog variations |
| Mission | "Corner Courier" (go/deliver), re-anchored to named downtown anchors |

Size: about 0.35 km² that you can drive and walk, at real scale.

### 2.2 Systems in the slice

1. Third-person walking: Humanoid rig, locomotion from our own or CC0 clips, foot IK.
2. Getting into and out of a parked car, using the seat and anchor JSON. No carjacking.
3. Driving with the ported `vehicle-dynamics` solver and tyre model on a PhysX Rigidbody at 100 to 120 Hz. Energy-based dents, with no parts coming off.
4. Traffic on the exported lane graph with signals: 25 to 35 simulated cars near the player, plus instanced cars further out.
5. A crowd on the sidewalk graph: 40 to 60 full-rig walkers near the player, plus mid-distance and far LOD bands, with pairs and idle behaviour.
6. Day/night: a realtime directional sun and moon with cascaded shadows, URP sky, streetlights (capped realtime pool plus emissives), emissive windows and car lights.
7. Weather: `weather/core.js` ported to C#, limited to clear and rain, with wet grip and wet-surface materials.
8. A minimal HUD: speedometer, objective text, and a minimap baked from the city export.
9. Quality tiers: MINIMAL, LOW, MEDIUM and HIGH, named like the browser build's tiers; each is a URP Pipeline Asset plus a Volume profile.
10. A `--smoke` player harness and parity tests: `dotnet test` for engine-free cores, plus batch-mode EditMode and PlayMode tests.

### 2.3 Out of scope (explicit)

- Weapons, combat and melee. Police, wanted level and crime. Economy, shops and interiors.
- Wardrobe and the character creator. Transit. Radio and voices (the slice keeps ambience and engine sound only).
- Water, animals, emergency services, activities, smashables, replay, photo mode, and save slots (settings only).
- The other districts beyond far massing. Motorbikes, boats and aircraft. Parts coming off cars, and fire.
- Baked GI of any kind (lightmaps, APV bakes, lighting scenarios), SSGI, ray tracing and path tracing. See section 9.
- Linux players on the Mint runner (optional, only if the owner installs the module; §8 Q4).
- Unity Asset Store content in the repo (local-only imports are allowed later, §4.6).
- Cover (lanes CV and CV-U) is beyond parity, so it is not slice work and changes no slice acceptance item. Its core runs alongside the slice; its Unity integration waits for U7a and U7b.
- VR, multiplayer, any web build of the Unity client, and any change to the JS client's runtime (maintenance-only since 2026-12-10). Allowed in OpenCity: `tools/city-export.mjs`, golden generators and the mission JSON export under `tools/`, the scripted bench route for the browser perf harness (U9), and the `unity-*` farm job kinds in `scripts/gpu-farm/` (U0; shared farm code, so it lands behind tests and without changing the existing kinds).

---

## 3. Tech choices

| Area | Choice | Reason |
|---|---|---|
| Engine | Unity 6.3 LTS, 6000.3.27f1 | Installed, licensed, and supported as LTS |
| Render pipeline | **URP 17.3**, Universal Renderer on the **Forward+** rendering path, Render Graph | Owner choice. URP is where Unity's new rendering work goes (HDRP is in maintenance mode), it is lighter for agents, and it scales down to MINIMAL. Forward+ lifts the per-object additional-light limit (the URP asset's Per Object Limit is ignored under Forward+), which a street full of lamps needs. Deferred/Deferred+ is an A/B for later, not the slice default |
| Lighting | Realtime directional sun and a second realtime directional moon (only one casts shadows at a time; the switch is cross-faded at dusk/dawn), main-light cascaded shadows, Soft Shadows quality per tier (Low/Medium/High tent filters), SSAO renderer feature on MEDIUM/HIGH, URP fog (Lighting window fog, colour driven by time of day). No baked lighting: Light Probe System is left on legacy groups with no bake, environment lighting comes from the sky | Matches what the browser build does today, with no bake step in the pipeline. Every light and shadow moves with the clock |
| Sky | Skybox/Procedural material driven by the sun angle (plus a moon/star layer in Shader Graph), environment lighting source = Skybox (Gradient as the MINIMAL fallback), updated at a capped rate | Cheap, fully realtime, and no HDRP physical sky needed for parity |
| Reflections | A small set of realtime reflection probes per block (box projection, Probe Blending, Probe Atlas Blending under Forward+), re-rendered time-sliced as the sun moves; one sky probe as fallback. 6.3 adds rotatable probe volumes in URP, useful for non-axis-aligned blocks | Wet streets and glass need reflections; time-slicing keeps the cost bounded |
| Local lights | Emissive window, lamp and car-light materials (night-factor driven, bloom does the glow), plus a **capped pool** of realtime point/spot lights nearest the camera (per-tier cap, shadows from the additional-light shadow atlas on HIGH only) | Hundreds of streetlights cannot all be realtime lights; the pool reassigns lights by distance each frame |
| Post | URP Volumes: Tonemapping (ACES or Neutral, chosen in U2), Bloom (Gaussian on HIGH, Dual/Kawase filter on lower tiers, new in 6.3), Color Adjustments, Vignette off by default, Motion Blur off | All URP Volume overrides; one Volume profile per tier plus time-of-day and weather volumes blended on top |
| Decals | URP Decal Renderer Feature (DBuffer technique on MEDIUM/HIGH, Screen Space on LOW; off on MINIMAL) with Decal Projectors for road markings, wear and puddles | Exact road paint without extra geometry |
| Streaming | Additive scenes per 192 m tile, grouped into 768 m cells. Addressables load meshes, materials and prefabs referenced from those scenes | No APV data, so the earlier "Build Settings scenes only" constraint (APV disk streaming vs bundles) no longer forces the choice; U1 picks Build Settings scenes or Addressable scenes by measurement. **U1 measured and chose Build Settings scenes (§6.2)** |
| Precision | A 768 m floating-origin rebase in one frame (transforms, Rigidbodies with `Physics.SyncTransforms`, particles, graph offsets). Absolute positions are stored as doubles | URP has no camera-relative rendering; physics and animation are single precision. Without the rebase they jitter beyond 4 to 8 km from the origin |
| Draw cost | **GPU Resident Drawer** = Instanced Drawing (URP asset; BatchRendererGroup Variants = Keep All, static batching off, Forward+ required), Small-Mesh Screen-Percentage culling per tier. GPU Occlusion Culling only after an A/B bench shows a gain. 6.3's Renderer Shader User Value (`SetShaderUserValue`) for per-car paint and per-window variation on one material | GRD suits a modular city. GPU occlusion can cost more than it saves in open scenes |
| LOD | Mesh LOD for props. Authored LOD Groups for buildings, LOD Cross Fade (Blue Noise on HIGH, Bayer below). Our own HLOD (merged block proxies plus octahedral impostors baked in Blender) out to 8 to 12 km | Unity 6.3 has no built-in HLOD |
| Ground | Mesh tiles for city streets, kerbs and plazas. Unity Terrain only for non-urban sections (after the slice) | Mesh tiles get GRD, decals and exact road geometry. GRD does not draw Terrain |
| Vehicles | A custom raycast/spherecast vehicle on a PhysX Rigidbody, using the ported GameSystems solver and tyres (Pacejka-lite), continuous-speculative collision. Unity has one global fixed timestep, so "100 to 120 Hz for the player car" means: either the whole PhysX scene at 100 Hz (budgeted in §3.1), or PhysX at 50/60 Hz with the tyre/suspension solver sub-stepped 2x inside the player car's FixedUpdate. U5 picks by measurement. **U5 measured and chose the whole scene at 120 Hz in `SimulationMode.Script` (§6.6)**. Traffic uses the same three simulation LOD bands as the browser game (full, cheap, kinematic or path-follow) | WheelCollider is too weak for player cars. There is no official Jolt integration in 6.3 |
| Deformation | The GameSystems dent maths ported to C#, applied with a Burst job or compute shader and written back through the Mesh API | Keeps parity with the A3 tuning, which still needs re-validation on PhysX |
| Crowds | Near: Mecanim with GPU skinning, and our own limb IK (`LimbIK`, U5e) only for the player and hero NPCs. Mid: lower-rate Animator. Far: baked vertex-animation textures (VAT) instanced through GRD/BRG, simulated with Burst arrays. **As built (U7b, accepted by the coordinator 2026-12-11):** mid and far are instanced baked pose meshes per cast (mid from a finer Mesh LOD level with more walk frames), not a lower-rate Animator or VAT, placed by Burst jobs; kept while they look right | The CPU (Animator plus AI) is the limit, not the GPU |
| DOTS | Not for gameplay. Burst jobs plus plain arrays for far traffic and far crowds | Mixing ECS with GameObjects adds friction for agents |
| Upscaling | URP asset Upscaling Filter: **Spatial-Temporal Post-Processing (STP)** on MEDIUM/HIGH (forces TAA), **FidelityFX Super Resolution 1.0** on LOW/MINIMAL. DLSS and FSR2/3 are not URP 6.3 asset options; a vendor plugin is a later option, not slice work | Verified in the 6.3 URP asset reference: the filters are Automatic, Bilinear, Nearest-Neighbor, FSR 1.0 and STP 1.0 |
| Rain | VFX Graph rain (camera-local volume) with a particle-system fallback on MINIMAL, wet-surface layer in the Shader Graph building/road materials (darker albedo, lower roughness, puddle mask), splash decals, rain fog density in the weather Volume | Matches the browser's rain set |
| Textures | BC7 for albedo and mask maps, BC5 for normals, BC6H for HDR, BC4 for single-channel maps. Mipmap streaming with a memory budget per tier. No Streaming Virtual Texturing | SVT is HDRP-only and experimental |
| UI and input | UI Toolkit and the Input System | The Input System lets the smoke harness inject real input events |

### 3.1 Tiers and budgets (design targets; U0/U9 measure them)

All figures are estimates for the RTX 3080 Ti dev box, on the slice benchmark route, with a release (IL2CPP) build. Each tier is a separate URP Pipeline Asset (with its own Universal Renderer data) plus its own Volume profile, selected through Quality levels, not one asset with runtime toggles, because shader variants and memory differ per tier. Each Unity tier must show at least what the browser tier of the same name shows.

| Tier | Target hardware | Resolution / upscale | Effects | Shadows | Local light pool (shadowed) | Crowd near/mid/far, physics cars | GPU frame p50 (3080 Ti) | Frame p95 (any thread) | VRAM | System RAM |
|---|---|---|---|---|---|---|---|---|---|---|
| MINIMAL | GTX 1060 / RX 580 | 1080p at 50%, FSR 1.0 | Gradient environment light, fog, no SSAO, no decals, no reflection-probe re-render (sky probe only), Bloom Kawase | 2 cascades at 1024, 120 m, Soft Shadows Low | 8 (0) | 15 / 60 / 200, 10 cars | ≤ 3 ms | ≤ 16.6 ms | ≤ 2.5 GB | ≤ 5 GB |
| LOW | GTX 1660 to RTX 2060 | 1080p at 67%, FSR 1.0 | Procedural sky, fog, screen-space decals, 1 probe per block (slow time-slice), Bloom Dual | 2 cascades at 2048, 200 m, Soft Shadows Medium | 16 (0) | 25 / 100 / 300, 15 cars | ≤ 4 ms | ≤ 16.6 ms | ≤ 3.5 GB | ≤ 6 GB |
| MEDIUM (default) | RTX 3060 / RX 6600 | 1440p, STP at 67% | Adds half-res SSAO, DBuffer decals, probe blending, wet reflections, Bloom Gaussian | 3 cascades at 2048, 400 m, Soft Shadows Medium | 32 (2) | 40 / 200 / 800, 25 cars | ≤ 6 ms | ≤ 16.6 ms | ≤ 5 GB | ≤ 7 GB |
| HIGH | RTX 3080 Ti | 1440p, STP at 83% (native + TAA if the budget holds) | Full-res SSAO, Probe Atlas Blending, faster probe time-slice, HDR 64-bit only if banding shows | 4 cascades at 4096, 800 m, Soft Shadows High | 64 (8) | 60 / 300 / 1500, 35 cars | ≤ 9 ms | ≤ 16.6 ms | ≤ 7 GB | ≤ 9 GB |

CPU budget on every tier: main thread ≤ 10 ms and render thread ≤ 8 ms, measured separately (crowd 3 ms + traffic 1.5 ms + physics 2 ms + URP culling and submission). Physics ≤ 2 ms per frame at 100 Hz near the player (up to 2 steps per 60 fps frame).
The GPU numbers are lower than the HDRP draft (no volumetrics, SSGI or PCSS), and the CPU side is now the likely limit on HIGH.
MINIMAL, LOW and MEDIUM are measured on the 3080 Ti as a proxy; that does not prove the target hardware. Treat the LOW GPU number as about 1/3 of what a GTX 1660 will see, and treat target-hardware claims as unverified until a run on such a card (§8 Q3).
Bench runs need the measuring machine to themselves: no editor slot jobs or other farm jobs on that PC during a §7 or tier-budget run.
These numbers are estimates until U0 and U9 measure them. Any tier that misses its budget by more than 20% goes back to its lane.

---

## 4. Repo and workflow

### 4.1 Repo layout

Decided: a new public repo, **`kblood/OpenCityUnity` (MIT)**. A `unity/` folder in OpenCity would inflate every OpenCity worktree and `gpu-run` snapshot, would mix Unity's gitattributes and merge driver with the npm tooling, and would make `ci.mjs` skip it.

```
OpenCityUnity/
  Assets/OpenCity/{Runtime,Editor,Tests/EditMode,Tests/PlayMode,Art,Scenes,Settings}
  Assets/OpenCity/Settings/Tiers/   URP Pipeline Assets + Renderer data + Volume profiles: MINIMAL, LOW, MEDIUM, HIGH
  Assets/OpenCity/**/*.asmdef        one per module
  Assets/OpenCity/Imported/          fetched city export + GLBs (content gitignored, .meta committed)
  Assets/AssetStore/                 owner's Asset Store packages, local only, whole folder gitignored (§4.6)
  Assets/ThirdPartyNotices/          licence files that ship with the game
  Packages/manifest.json, packages-lock.json   GameSystems C# kits pinned by git URL + commit
  ProjectSettings/                   Force Text, Visible Meta Files
  tools/ fetch-opencity.mjs, fetch-assets.mjs, unity-run.mjs, check-asset-store.mjs, smoke/
  opencity.lock.json                 pinned OpenCity commit + city-export sha256
  assets.lock.json                   large binaries by URL + sha256
  LICENSE (MIT), ASSETS-LICENSES.md, ASSET_STORE.md, .gitignore, .gitattributes
```

Decided: the engine-free C# kits live in **GameSystems under `unity/`**, following the Godot addon pattern (`godot/`):
`GameSystems/unity/Packages/com.gamesystems.<kit>/` with:
- `Runtime/Core/`: an asmdef with `noEngineReferences: true`, testable with `dotnet test` with no editor and no licence. An asmdef is not a csproj: each kit also needs a hand-written SDK-style test project (netstandard2.1 library, C# LangVersion 9 to match Unity, globbing the `Runtime/Core/*.cs` files) kept **outside** the package's Unity-visible folders, e.g. `GameSystems/unity/dotnet/<Kit>.Tests/`. The "never commit `*.csproj`" rule applies only to Unity-generated project files at the project root. Core uses `double` and no Burst/Unity.Collections; Burst jobs live in `Runtime/Unity/`. .NET SDKs 6 to 10 are installed on this PC;
- `Runtime/Unity/`: the adapter;
- `Tests/`: goldens generated from the JS exports;
- `LICENSE-NOTES.md`.

Lanes work in their own GameSystems worktrees from `origin/main` under `C:/Devstuff/GameDev/temp/` and never touch the main GameSystems checkout (it is dirty with another session). Project edits are ported upstream into the kits and generalised, never dropped.

### 4.2 Git and LFS policy

- Settings from day one: Force Text serialization, Visible Meta Files, Asset Database v2, Enter Play Mode with domain reload off, one asmdef per module.
- Always commit `.meta` files (except under `Assets/AssetStore/`, which is ignored with its `.meta` files). Never commit `Library/`, `Temp/`, `Logs/`, `UserSettings/`, `Builds/`, `*.csproj`, `*.sln` or `.snap`.
- `.gitattributes`: Unity YAML files (`.unity .prefab .asset .mat .anim .controller`) use `merge=unityyamlmerge` and `eol=lf`. Binaries are marked `binary`.
- Each clone registers UnityYAMLMerge (`6000.3.27f1/Editor/Data/Tools/UnityYAMLMerge.exe`) in its local git config. Never commit it.
- **No Git LFS at first.** On a public repo every clone, fork and farm checkout counts against the owner's LFS bandwidth. Instead:
  - commit only exported assets, capped at 5 MB per file by a pre-commit hook and a CI check;
  - keep sources (.blend, masters) in plain git on the Pi store, as today (never Forgejo);
  - put large shipped packs in GitHub Release assets, pinned by sha256 in `assets.lock.json`. Full-resolution ambientCG / Poly Haven textures always go this way, never into git;
  - revisit LFS when committed binaries in history pass **1 GB**. A CI check reports `git count-objects -vH` size-pack on every push.
- **Generated world content is a build output, not source.** Tile scenes, generated meshes and colliders are produced in an editor slot from the pinned city export plus generator commit, then stored as broker artifacts or Release assets keyed by those two hashes. Only the generator C# and the hand-made bootstrap scenes are committed. Generated scenes get deterministic GUIDs (written `.meta` files derived from the tile id).
- Fetched files under `Imported/` keep their `.meta` committed, so GUIDs stay stable. Trap: if Unity opens a project whose `.meta` has no asset, it deletes the orphan `.meta` and later re-creates it with a new GUID. So `fetch-assets.mjs` must run (and verify sha256) **before** any editor start in a slot, and `unity-run.mjs` refuses to start the editor while any locked asset is missing.
- Commit and push as work lands, staging only your own hunks; never stash, force-push, reset to a remote ref, or rewrite shared history.

### 4.3 Headless commands

`U="C:\Program Files\Unity\Hub\Editor\6000.3.27f1\Editor\Unity.exe"`. Agents never run it directly; they go through `tools/unity-run.mjs`, which on Windows starts every editor (EditMode, PlayMode, builds) on a private desktop (`tools/private-desktop.ps1`, the same launcher as OpenCity's `scripts/lib/private-desktop.ps1`): a PlayMode run's hidden `UnityContainerWndClass` window once took the user's foreground on the Default desktop. `UNITY_RUN_PRIVATE_DESKTOP=0` needs `OPENCITY_ALLOW_VISIBLE=1`.

| Job | Command (inside a slot) | Exit codes |
|---|---|---|
| Engine-free tests | `dotnet test` on the `Runtime/Core` projects | 0 = pass |
| EditMode tests | `U -batchmode -nographics -projectPath <slot> -runTests -testPlatform EditMode -testResults <abs>/results.xml -logFile -` (no `-quit`) | 0 pass, 2 failures, 1 error |
| PlayMode tests | Same, with `-testPlatform PlayMode`. Drop `-nographics` for tests that render (those go through the GPU lock) | Same |
| Windows build | `U -batchmode -nographics -quit -projectPath <slot> -buildTarget StandaloneWindows64 -executeMethod OpenCity.EditorTools.Ci.BuildWindows -logFile - -- --out <slot>/Builds/win64 [--dev]` | 0 when BuildResult is Succeeded |
| Player smoke | via `node scripts/gpu-run.mjs --lane=<x> -- OpenCity.exe -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12 -logFile <out>/player.log -- --smoke <route> --tier high --warmup 300 --frames 1800 --out <out>`. On this PC it runs headless by default (gpu-run adds `--offscreen`: window hidden, no focus taken, cameras render off screen); `--windowed` for perf benches. Never `-batchmode`, `-nographics` or `-headless`, or nothing renders. Input is set to `IgnoreFocus` at runtime, not in ProjectSettings ([evidence/u0-headless](evidence/u0-headless/README.md)) | 0 pass, non-zero names the failed check |

The smoke harness lives in the game. It starts from a `[RuntimeInitializeOnLoadMethod]` that is active only when `--smoke` is passed. It does three things:
1. It drives real input through Input System events on a virtual device.
2. It takes chase-cam screenshots at named anchors.
3. It writes `results.json`:
   - from `FrameTimingManager`: CPU main, render-thread and GPU p50/p95/p99/max, plus hitch counts;
   - from `ProfilerRecorder`: System Used, GC Reserved and Gfx Used memory, draw calls, SetPass calls, batches and triangles.

Use release builds for frame times and dev builds for the full set of counters. Every GPU-using run (rendering player, rendering PlayMode test) goes through `gpu-run`, one job at a time, at most 4 steps per job; renders and logs are moved out of the worktree after each job.

### 4.4 Parallel agents

- **The licence sets the limit, not the number of agents.** Verified from Unity's licence-compliance page: a seat runs on one machine at a time, and "a separate license is required for build machines". The concurrent-instance count per seat is not stated in any Unity source. Whether batchmode test/build jobs on the seat's own PC count as a "build machine" is open (§8 Q1). **Owner decision 2026-12-10: 3 slots.** `unity-run.mjs` defaults to 3; a `C:\UnitySlots\slots.json` with `{ "slots": 2 }` drops the machine back to 2 if the Q1 answer requires it.
- **Many code lanes, few editor slots.** Agents edit C#, data and YAML in their own git worktrees and never open Unity. A worktree has no `Library/`. No junctions.
- **`tools/unity-run.mjs`** works like `gpu-run`:
  1. It snapshots the lane to a `gpu/<lane>/<job>` ref.
  2. It takes a slot from a semaphore of 3 slots (**`C:\UnitySlots\s1..s3`**, lock under `C:\UnitySlots\.locks\` for every caller, FIFO tickets). Until the U0 close-out the lock lived under `OPENCITY_LOCK_ROOT`, which differs between lanes, so two lanes could each see both slots free.
  3. It runs `git checkout --force <sha>` and `git clean -fdx -e Library -e Logs -e Assets/OpenCity/Imported -e Assets/StreamingAssets/Generated -e Assets/AssetStore`, then re-verifies the fetched content by sha256. Without the excludes every job would wipe fetched and local Asset Store content and pay a full reimport.
  4. It runs the argv from the allow-list.
  5. It copies `test-results/` back to the lane.
  - Slots start staggered, because of a known floating-licence loss when several instances start at once.
- **Warm Library per slot.** A new slot is seeded with `robocopy /MIR` from a warm slot. Expect 20 to 60+ GB per slot as the city grows. U0 measured 1.6 GB for a cold slot on the test scene and 4.5 GB for a slot that has built an IL2CPP player (§6.1); re-measure after the U1 import. **`unity-run.mjs` refuses to start a slot when C: has < 50 GB free.** (C: had about 464 GB free on 2026-12-09.)
  - Seeding is a `unity-run` command: `node tools/unity-run.mjs --seed-slot=<n> [--from=<m>]`. It copies only from a warm slot that nobody holds, only while no job waits in the queue, holds both slots' locks for the copy, skips `Temp/`, `Logs/`, `Builds/` and `test-results/`, and refuses when the copy would leave < 50 GB free.
  - **s3, 2026-12-10:** seeded from s2 (1.5 GB, 7.2 s; C: 404.2 GB free before, 402.6 GB after). Its first job was ready 88.3 s after the request, including a full script recompile (the copied Bee graph points at the donor's path), and the next 13.4 s. Evidence: [`docs/evidence/u0-platform/`](evidence/u0-platform/README.md). Seed from the slot whose checkout is nearest the work that will run there.
  - The farm runner passes its local `unitySlots` (default 2) as `--slots`, so farm editor jobs use s1 and s2 until the licensed PC's runner config says `"unitySlots": 3`. Lanes calling `unity-run` directly get all 3.
- **Unity Accelerator** (planned): on this PC on localhost (port from local config, not the repo), with namespace `opencity-6000.3.27f1`, shared by the slots and the owner's interactive editor. **Deferred at the U0 close-out**: see D1 in §6.1. Until then the warm Library per slot is the only cache. D1's "third slot" trigger fired on 2026-12-10; it stays deferred because the install needs the owner (a Windows service with administrator rights) and a cold import is still about 1.5 minutes. The platform lane re-checks it after the U1 import.
- **Collision rules:**
  - Each lane claims the `.unity` scene or prefab files it edits in the agent-db task queue, one lane per file.
  - World content is generated by editor scripts from the city export, so the diffs are C#, not YAML.
  - Changes to `ProjectSettings/`, `Packages/manifest.json` and the tier Pipeline Assets go only through the platform lane (U0, later its owner). U0 pre-sets the known ones (quality levels, fixed timestep, physics layers, GRD), and later requests go through the agent-db queue with a same-day turnaround. Where possible, set values from code at startup instead.
  - Cancel only your own recorded pid; never kill by command-line match.
- **Domain reload off.** Tests reset their static state, and a lint flags mutable static fields.
- Phase 2, after the slice: a long-lived batchmode editor per slot with a command queue and a watchdog.

### 4.5 Farm integration

Add two job kinds to `scripts/gpu-farm/core.mjs` and `runner.mjs`, modelled on the existing Blender kind (read `docs/GPU_FARM.md` first):

| Kind | Where it runs | Allow-list |
|---|---|---|
| `unity-editor` | Only the one licensed editor machine (this PC). It advertises `unity: 6000.3.27f1` and `unitySlots: N` | `-runTests -testPlatform EditMode/PlayMode/StandaloneWindows64`, `-testFilter`, `-testCategory`, `-assemblyNames`, `-executeMethod OpenCity.EditorTools.Ci.*`, `-buildTarget StandaloneWindows64/StandaloneLinux64`, and `--` args. The runner adds `-batchmode`, `-projectPath`, `-logFile -`, `-testResults` and the cache flags itself |
| `unity-player` | Any GPU runner: this PC (D3D12), the 5090 (D3D12), and the Mint XTX (Vulkan; Linux player only, if the module is installed) | Only `OpenCity.exe` or `OpenCity.x86_64` from a fetched artifact, plus `-screen-*`, `-force-d3d12`, `-force-vulkan`, `-logFile` and `-- --smoke ...` |

- Built players need no licence, so smokes fan out to all 3 GPUs. A/B pairs run on the same machine.
- Builds move as broker artifacts keyed by sha + target + flavour. They never go through git or gpu-run snapshots.
- Move renders and logs out of the worktree after each job (the 242 MB push failure).
- The Mint runner gets no editor and runs only Linux players under the logged-in X session; never touch Bonsai, `~/llm`, `~/.cache`, `~/.ollama` or user files there, and no sudo. On the 5090 machine, never touch `C:\LLM\gpu-farm` work folders except through the farm protocol.
- Local builds that include `Assets/AssetStore/` content are tagged `flavour=local-assetstore` and never published as public artifacts or Release assets.

### 4.6 Licensing and Asset Store policy

- **Unity seat.** Active on this PC. Personal applies only under $200k of revenue and funding in the last 12 months (verified on unity.com). The Made with Unity splash screen is optional on Unity 6 (verified). A mandatory credits attribution is **unverified**; read the current Unity Editor Software Terms before the first public build. Build machines need their own licence (verified; §8 Q1).
- **Code:** MIT. C#, character code included, is written fresh or ported only from the CharacterCreator MIT snapshot `dc664c07`. CharacterCreator is GPL-3.0-or-later from 2026-10-03.
- **Committed assets:** CC0, MIT, Apache or CC-BY with credit only, never NC/ND; new assets are CC0. Original content only: no real brands, no names, art or map from any existing game. glTFast is Apache-2.0. The ez-tree MIT notice travels with the trees. MPFB the Blender add-on is GPL, but that does not reach exported meshes; use only the CC0 MakeHuman system assets and check each community asset's licence. Unity packages (URP etc.) are under the Unity Companion Licence and are pulled by `manifest.json`, never vendored.
- **Unity Asset Store content (owner's packages):**
  - Imported locally by the owner only; agents cannot download them. Never committed, never in a Release asset, broker artifact or public build.
  - Convention: every Asset Store package is imported or moved under `Assets/AssetStore/<Publisher>/<Package>/`. `.gitignore` ignores `Assets/AssetStore/` and `Assets/AssetStore.meta`. Packages that insist on their own top-level folder are moved after import, or listed in a local, untracked `asset-store.local.json` that `.git/info/exclude` covers.
  - `tools/check-asset-store.mjs` runs as a pre-commit hook and in CI: it fails if any tracked path is under `Assets/AssetStore/` or is listed in the local manifest, and if any committed `.meta`/YAML references a GUID that lives only in Asset Store content (so the public repo always builds without it).
  - The public game must run with CC0 fallbacks; Asset Store content may only be an optional local override (e.g. a material or prefab swap set chosen by a local config).
  - `ASSET_STORE.md` documents the folder, the check, and the licence note: the Standard Unity Asset Store EULA allows use inside a shipped game for the licence holder but not redistribution of the source assets, so a public repo can never contain them. Each package's own licence terms are recorded locally before use in a sold build.
- `tools/asset-licences.mjs` is extended to scan Unity `Assets/` (excluding `Assets/AssetStore/`), and fails on any asset without a ledger entry.
- Before any sold build: add the per-file ledger for the vehicle GLBs (Mote, Vireo, Halden), and drop `public/audio/scanner.pcm` (no provenance).
- No secrets, IPs, hostnames with credentials or usernames in any repo. Runner hosts come from local config.

---

## 5. Port strategy

### 5.1 City data: export, do not port the generator

The JS real-scale pipeline (`?world=real`) stays the only city generator (one source of truth). It is deterministic (REAL_SEED 1704, tile and graph hashes) and already runs headless in Node.

A new `tools/city-export.mjs` in OpenCity writes `opencity.city-export.v1`:
- the compiled world-layout document (sections, districts, 768 m cells, 192 m tiles anchored at -48);
- per 192 m tile, a binary file plus a JSON index, holding:
  - street centre lines with their class and cross-section;
  - the lane graph with junction control and signal offsets;
  - the sidewalk graph, parking slots and kerb runs;
  - sites as archetype id plus parameters;
  - props, trees, streetlight positions, colliders and named anchors;
- far-field massing per cell;
- `city.lock.json` with the generator commit, seed, schema version and per-file sha256. Unity refuses an export whose hash does not match.

The conversion from right-handed to left-handed coordinates (negate X, mirror yaw `atan2(x, z)`) happens once, in the Unity reader. An anchor round-trip golden tests it.
Porting the generator would cost 25 to 40 lane-days, plus permanent double maintenance. The exporter costs 4 to 6.

### 5.2 Systems: port now vs later

| System | Slice? | How |
|---|---|---|
| Vehicle dynamics and tyres | Yes | C# port with JS goldens, running on PhysX. Tolerance: 1e-6 relative per single step on recorded inputs; whole-run trajectories use 1e-4 relative on end state and summary stats (JS vs .NET libm last-bit differences) |
| Vehicle damage (dents, glass) | Dents only | Dent maths ported; Burst or compute deformation |
| Car entry/exit | Yes (carjack of slow traffic cars since 6.17) | Seat and anchor JSON as data, played by our own pose player (`VehiclePose`) over Mecanim, hands by our own `LimbIK` (no Animation Rigging; user decision, §6.11) |
| Traffic (IDM, MOBIL, signals, junctions) | Yes | C# port; goldens from `tools/real-traffic-sim.mjs` |
| Pedestrians / crowd | Yes (walk, pairs, idles) | Kit logic in C#; presentation is native |
| Weather core | Yes (clear and rain) | Port `weather/core.js` with seed goldens; native URP visuals |
| Time of day | Yes | Clock, sun and moon maths ported; URP sky, light and Volume blending native |
| Missions | Runner plus 1 mission | Missions exported as JSON, re-anchored to named anchors; C# runner |
| HUD, minimap, route search | Minimal | UI Toolkit; minimap baked from the export |
| Quality tiers, host, event bus | Yes | C# host shaped like `gs_host`; tier names and switches match the browser's MINIMAL/LOW/MEDIUM/HIGH |
| Save/load | Settings only | Later: same JSON schemas, if the owner wants saves shared |
| Police, wanted, crime, combat, weapons, economy, shops, wardrobe, transit, radio, water, animals, replay | No | Later waves, same rules: logic ported with goldens, presentation native |
| Legacy 48 m generator, vehicle-render batching, Jolt and cannon adapters, WebAudio synth, the warm-up gate | Never | Dropped |

Rules for every port:
- Constants and catalogs move into versioned `*.data.json` contracts that JS, Godot and C# all read.
- Goldens are generated from JS and checked in CI on both sides.
- Presentation is never ported from three.js; it is rebuilt natively.
- New ideas are tried in the browser build first, then ported. **Since 2026-12-10** new features go straight into Unity (the browser build is maintenance-only); ports of existing JS systems still take their goldens from JS.

### 5.3 Asset pipeline

| Asset | Slice route | Later route |
|---|---|---|
| Cars | glTFast on the existing Mote, Vireo and Halden GLBs, keeping part node names (doors, hood, wheels, pivots, light emitters) | Unity target in `carkit/export.py`: FBX with `_LOD0..2`, named URP material slots (paint with clear coat, chrome, glass, rubber, lamp emissive), UV1 for livery and wear. One design source, two exports |
| Characters | MPFB base body to FBX with blendshapes, Humanoid avatar mapped from `humanoid/bone_maps.data.json`; glTFast as a stop-gap | Higher-resolution CC0 skins, Shader Graph skin/hair |
| Buildings | New CC0 modular URP kit made in Blender, trim-sheet based, keyed by the `buildings/real-catalog.js` archetype ids and facade params. Shader Graph (URP Lit) facades with interior mapping and night-factor window emissives | Wider archetype coverage, enterable tiers A and B |
| Far field | Blender-baked block proxies and octahedral impostors (CC0), with an emissive night variant | Same, for all W0 sections |
| Trees, props | glTFast on existing GLBs | Re-authored as needed |
| Audio | OGG/WAV import as is; licence files go into `Assets/ThirdPartyNotices/` | Real voice pack (V1) |
| Textures | BC7, BC5, BC6H, BC4 with mipmap streaming | — |
| Owner's Asset Store packs | Not used in the slice acceptance | Local-only overrides under `Assets/AssetStore/` (§4.6) |

Blender exports run headless from the existing Blender 5.2 pipeline. Sources stay on the Pi store.

---

## 6. Lanes

Model suggestions: Opus at high/xhigh effort for graphics, shaders, lighting and animation; Sonnet for plumbing, ports and tools; Haiku or Luna lanes for running tests and reviewing screenshots. All acceptance checks use `results.json` numbers and screenshots from farm runs.

| Id | Goal | Depends on | Acceptance (verifiable) | Model | Lane-days |
|---|---|---|---|---|---|
| **U0** | Repo and CLI skeleton: public `kblood/OpenCityUnity` (MIT), empty URP 17.3 project on Forward+ with GRD on (one test scene: ground plane, sun, procedural sky, a few cubes), 4 tier Pipeline Assets + Volume profiles as stubs, settings from §4.2, `Assets/AssetStore/` ignore + `check-asset-store.mjs` + `ASSET_STORE.md`, asmdefs, `Ci.BuildWindows`, a `--smoke` harness (screenshot, FrameTimingManager, ProfilerRecorder, `results.json`), `unity-run.mjs` with 2 slots on `C:\UnitySlots` and the Accelerator, and the `unity-editor` and `unity-player` farm kinds with an artifact store | — | (1) A `unity-editor` job builds a Windows player headless with exit 0 and a logged build size. (2) A `unity-player` job runs that build on this PC **and** on the 5090: each returns a 2560x1440 PNG that is not black, and a `results.json` with ≥ 1,000 frames, GPU p50/p95, and System and Gfx memory, for each of the 4 tiers. (3) One EditMode test and one `dotnet test` pass through `unity-run`. (4) Records cold-import time, Library size and warm editor start time. (5) A second job on a warm slot starts in ≤ 90 s. (6) Release build is IL2CPP. (7) A tracked dummy file under `Assets/AssetStore/` makes the pre-commit check fail. (8) The slot guard refuses to start with < 50 GB free (simulated) | Sonnet | 5 |
| **U1** | City export and Unity importer: `tools/city-export.mjs` in OpenCity (pinned commit), plus an editor importer that builds Ledger Heights tiles (roads, kerbs, sidewalks, building massing, colliders, anchors, streetlight sites) as additive scenes, plus floating origin | U0 | Export hash is stable across 2 runs. Anchor round-trip golden passes (error ≤ 1 mm, yaw ≤ 0.01°). A top-down screenshot overlays the browser minimap within 0.5 m. Measured road widths and storey heights match the export within 2%. Crossing a 768 m rebase leaves no position jump > 1 mm on the player or on Rigidbodies | Sonnet | 12 |
| **U2** | *(running since 2026-12-10; the split into U2a and U2b below governs follow-up only)* URP look and building kit: CC0 modular towers and podiums per archetype, Shader Graph (URP Lit) facades with interior mapping and window emissives, street furniture, URP decals for road markings, wet-surface layer, tier Pipeline Assets and Volume profiles filled in (MINIMAL, LOW, MEDIUM, HIGH) | U0 (U1 for placement) | Covers 100% of the slice's archetype ids. Chase-cam shots at 6 anchors × 4 tiers. HIGH static-camera GPU p50 ≤ 6 ms on the 3080 Ti before traffic and crowd. Every material is Shader Graph or URP Lit (lint). Every asset has a ledger entry; zero references into `Assets/AssetStore/` | Opus high | 14 |
| **U2a** | Modular building kit: CC0 modular towers and podiums per archetype, street furniture, URP decals for road markings, tier Pipeline Assets and Volume profiles filled in (MINIMAL, LOW, MEDIUM, HIGH) | U0 (U1 for placement) | U2's acceptance without the facade shader: covers 100% of the slice's archetype ids. Chase-cam shots at 6 anchors × 4 tiers. HIGH static-camera GPU p50 ≤ 6 ms on the 3080 Ti before traffic and crowd. Every material is Shader Graph or URP Lit (lint). Every asset has a ledger entry; zero references into `Assets/AssetStore/` | Opus high | 8 |
| **U2b** | Facade Shader Graph (URP Lit): interior mapping, window emissives driven by a night-factor input (U3 drives it), wet-surface layer (darker albedo, lower roughness, puddle mask; U3 drives the wet input) | U0 (U2a's kit for the shots) | Every U2a facade uses it, and U2's lint, ledger and HIGH GPU p50 ≤ 6 ms checks still hold with it on. Chase-cam shots at the 6 anchors × 4 tiers at night factor 1 and wet factor 1 | Opus xhigh | 6 |
| **U3** | Lighting, sky, day/night and rain (URP): realtime sun and moon with cascaded shadows and dusk/dawn hand-over, procedural sky + moon/stars, sky-driven environment light, fog by time of day, time-sliced realtime reflection probes, the capped local light pool for streetlights, emissive night factor for windows, lamps and car lights, Volume blending for time of day and weather, rain VFX, wet-surface hookup and splash decals | U1, U2a (a first archetype subset is enough to start), U2b (for the emissive and wet hookup), U3w | A 24-hour time-lapse of 12 shots per tier with no shadow acne, cascade seams or popping in the light pool (reviewer check, plus numeric: light pool reassignment ≤ 0.3 ms main thread, probe re-render ≤ 0.5 ms GPU per frame on HIGH). Night shots: every streetlight site within 60 m is lit (emissive or pooled light, logged). Rain wets the surfaces and lowers grip (value read from `results.json`). Tier budgets of §3.1 hold with lighting on | Opus xhigh | 7 |
| **U3w** | Weather core port: `weather/core.js` to engine-free C# with seed goldens, plus the time-of-day clock and sun/moon maths | U0 | Weather and sun/moon goldens match JS for 3 seeds in `dotnet test`. No UnityEngine reference in Core | Sonnet | 2 |
| **U4** | Vehicle core port: `vehicle-dynamics` solver and tyres plus dent maths to engine-free C# in GameSystems `unity/`, with JS goldens | U0 | `dotnet test`: per-step solver and tyre goldens within 1e-6 relative; 3 scripted runs (launch, brake, slalom) within 1e-4 relative on end state. Dent energy goldens within 1e-6. No UnityEngine reference in Core | Sonnet | 7 |
| **U5** | Driving in Unity: PhysX rig for Mote, Vireo and Halden, camera, dent deformation, headlights/tail lights (emissive plus pooled lights), engine audio. Timestep choice (§3 Vehicles) | U1, U4 | A scripted drive-loop smoke with real input for each car: lap time within 5% of the browser build on the same route, no pass-through (contact gap ≤ 2 cm), and a 30 mph wall hit gives a dent with max vertex displacement ≥ 3 cm logged in `results.json` plus before and after shots. Physics ≤ 2 ms per frame | Opus high (feel) | 8 |
| **U5e** | Car entry and exit: seat and anchor JSON, the browser's takes on our own pose player and limb IK (no Animation Rigging) | U5, U7a | Enter and exit at all 3 cars; numeric check: character colliders never overlap car body colliders by > 2 cm during the clip (logged), plus shots | Opus high (animation) | 3 |
| **U6-core** | Engine-free traffic core, started early: GameSystems `com.gamesystems.traffic` with IDM, MOBIL, junction conflict rules and SIG-1's actuated signal controller (GameSystems `extensions/traffic-signals/controller.js`), on a test lane graph (a synthetic 4-way plus a crossing and a short arterial cut from the city export) | U0 (dotnet only, no slot) | `dotnet test`: IDM and MOBIL per-step goldens within 1e-6 relative, from OpenCity's `src/systems/traffic/model.js`. Signal phase timelines (stage, interval, remaining) match JS within 1e-6 for 3 plans × 3 seeds, including pedestrian calls and coordination. Junction entry order and conflict counts on the test graph match the JS sim for 3 seeds. Package layout as `com.gamesystems.core/weather/vehicles`: noEngineReferences asmdef, stable-GUID `.meta`, `unity/dotnet/Traffic(.Tests)`, goldens from a committed node script, tag `com.gamesystems.traffic/v0.1.0`. No UnityEngine reference in Core | Sonnet | 3 |
| **U6** | Traffic in Unity: the U6-core package on the exported lane graph, with 3 simulation bands and far instanced cars (GRD, Shader User Value paint) | U1, U4, U6-core (U5 for car visuals) | Junction entries and conflicts per seed match `real-traffic-sim.mjs` within 2%. A 10-minute soak with 35 near cars has zero stuck cars and red-light runs equal to the JS sim's count for the same seed (expected 0). CPU cost ≤ 1.5 ms. Tier shots show the far band | Sonnet | 5 |
| **U7a** | Player locomotion: Humanoid rig, locomotion from our own or CC0 clips, foot IK. Starts now on a stub scene, moves into the city when U1 lands | U0 (U1 for the city walk) | Player-walk smoke: planted-foot world drift during stance ≤ 5 cm (logged) | Opus high | 5 |
| **U7b** | Crowd: near, mid and far (VAT) on the sidewalk graph with pairs and idles | U1, U2a, U7a (rig and locomotion) | Visible walkers per tier hit the §3.1 counts. Crowd CPU ≤ 3 ms on HIGH. Zero walkers in roads outside crossings over 10 minutes | Opus high | 7 |
| **U8-core** | Engine-free mission core, started early: GameSystems `com.gamesystems.missions` (the runner of GameSystems `extensions/missions`), a mission JSON export from OpenCity (`tools/`, Corner Courier first, anchors by name, versioned schema) and its goldens | U0 (dotnet only, no slot) | `dotnet test`: runner goldens match JS (state, objective and event sequence per step on recorded inputs, for every exported mission). The JSON export hashes the same across 2 runs. Package layout and tag as U6-core (`com.gamesystems.missions/v0.1.0`). No UnityEngine reference in Core | Sonnet | 2 |
| **U8** | Mission and HUD in Unity: the U8-core runner on re-mapped anchors, Corner Courier, speedometer, objective text, minimap | U1, U8-core (U5 and U5e for the drive leg) | An end-to-end smoke completes Corner Courier with scripted input, exit 0. No two UI Toolkit element rects intersect at 1080p and 1440p (PlayMode test), plus shots. (The runner goldens moved to U8-core) | Sonnet | 4 |
| **U9** | Bench and parity acceptance: benchmark route in both clients, parity checklist runner, A/B harness, browser comparison runs per tier, blind review pack | U0, then all lanes | §7 measured on the 3080 Ti for all 4 tiers, the same route in both clients. Report with the parity checklist, p50/p95, memory and review scores. GPU occlusion A/B result recorded | Sonnet (Opus for review prompts) | 6 |
| **CV** | Cover core, K1 now (beyond parity, not slice work): GameSystems `com.gamesystems.cover`, engine-free C# written fresh from OpenCity `docs/COVER_PLAN.md` §3.1, §4, §5 and §11: config and schema loader, geometry (2D OBB, segment vs OBB, 2.5D lip test, mm rounding), vehicle shape, sources (pole filter, panel merge, interior faces), per-tile rail and slot generation with stable ids, keep ranks and sub-cell caps, sector masks and the exact lip test, spatial and dynamic car grids, store, reservations, the cheapest-first query with a resumable ray budget, provider, exposure, profiles, a debug SVG and a bench over the real tiles. Box-nav and the remaining K2 core follow in the same lane once K1 lands | U0 (dotnet only, no slot); tile box data from the city export | COVER_PLAN §12.3's CV-K1 checks in `dotnet test`: ≥ 40 golden vectors pass. Two generations give the same sha1, six permuted 3×3 load orders give identical bytes, and a tier change keeps every kept slot's id. Over all real tiles: 0 slots inside inflated boxes, on water or off ground; 0 rails from interior faces or pitched boxes; the median rails per tile is reported. `protects` ≤ 2 µs and a K=8 query with stub rays ≤ 0.1 ms (median). A purity test finds no UnityEngine, `System.Random`, `DateTime`, `Math.Atan2/Sin/Cos` or `Math.Round` in Core. Package layout and tag as U6-core (`com.gamesystems.cover/v0.1.0`) | Sonnet (Opus high to review the generator SVGs) | 4 |
| **CV-U** | Cover in Unity: `CityCoverBuilder` from the city export, `PlayerCoverDriver` (Input System), shoulder camera, `ICoverRaycaster` on the City and Vehicle layers, cover clips on the U7a rig, NPC use once police and criminal NPCs exist, a playable demo through `gpu-run` | CV, U7a, U7b; the owner's answers to COVER_PLAN §14 (below); the NPC part also needs the later AI/police wave | Set when it starts, from the answers. At least: a real-input player cover smoke (enter, slide, pop-up, leave) with chase-cam shots on 4 tiers, and cover cost within COVER_PLAN §10.2 | Opus high (feel, camera, animation) + Sonnet | about 6 (re-set when the questions are answered) |

**How the U2 split applies.** The U2 lane that started on 2026-12-10 keeps its whole row, branch and files: it delivers U2a, and U2b as far as it gets (its first increment already has facade, glass and ground Shader Graphs). The split governs only follow-up work. When U2 closes, any U2b item it has not passed becomes its own U2b lane in its own slot, and U3 may start on U2a plus a first archetype subset without waiting for all of U2b.

**Cover and the open questions.** COVER_PLAN was written JS-first; the cover system is now Unity-only, so it has no JS source of truth. The inputs of its goldens (box and car sources of the fixture worlds and the real tiles) come from the OpenCity city export through a committed node script. The expected outputs are hand-checked fixture vectors plus frozen C# outputs, reviewed through the debug SVG. The 14 questions in COVER_PLAN §14 are still open:
- **CV builds now (no open question):** everything in its row. Three data values that depend on a question go into `cover.data.json` with COVER_PLAN's recommended default, marked pending: glass stops bullets (Q4), hand exposure 0.15 during blind fire (Q7), bins are concealment only (Q11).
- **Waits for answers:** the player controller's entry and exit rules and bindings (Q1 the Q key, Q2 tap or hold, Q3 auto-crouch) and the HUD prompts (Q14), which all belong to CV-U; whether cars stop police bullets on every tier (Q4, final values); the new box props (Q5, an asset lane; CV's sources already take generic prop boxes); wanted, arrest, armed-criminal and gang behaviour and their profiles (Q6, Q9, Q10); dash, vault and wrap on every tier (Q8).
- **Overtaken by the 2026-12-10 decision, for the owner to close:** the OpenCity branch (Q12; nothing lands in OpenCity) and when the Unity port starts (Q13; the core starts now).

Total: about 90 lane-days for the slice as estimated, unchanged by the splits (U2 14 = U2a 8 + U2b 6, U7 12 = U7a 5 + U7b 7, U6 8 = U6-core 3 + U6 5, U8 6 = U8-core 2 + U8 4). Cover adds about 10 outside the slice (CV 4, CV-U about 6). Done by 2026-12-10: U0, and U1 well ahead of its 12-day estimate (§6.2); U3w and U4 have landed as GameSystems packages (`com.gamesystems.weather/v0.1.0`, `com.gamesystems.vehicles/v0.1.0`); U7a has passed on the stub scene and, in its follow-up, the city walk and the stair gait (§6.5).

**Critical path, counted from 2026-12-10 (day 0, U1 done):** with U1 closed early, the path moves to the look and crowd chain: U2a (~8, inside the running U2) → U7b (7) → U9 acceptance (~4) ≈ **19 lane-days**, plus up to 3 review rounds: about **4 weeks** of wall-clock from 2026-12-10. The other chains:
- Drive: U5 (8, from now) → U5e (3; U7a is done by day 5) → U8 drive-leg tail (~2) → U9 ≈ 17 lane-days, close behind.
- Look: U3 (7) starts on U2a's first archetype subset and finishes with U2b's emissive and wet inputs: about day 15 if the running U2 lane does U2a then U2b (14).
- Traffic: U6-core (3) now → U6 (5) → about day 8.
- Missions: U8-core (2) now → U8 (4) → about day 6, plus its drive-leg tail after U5e.
- Cover: CV (4) now; CV-U (about 6) after U7b → about day 21, off the slice's path.
- The U2 split is what keeps this short: U7b and U3 start on U2a and do not wait for all of U2b. If U2a slips, the whole path slips day for day; if U2b slips, only U3's hookup does.

Order:
- Done (2026-12-10): U0 and U1. U3w and U4 have landed.
- Now: U2 (running), U5, U7a (stub scene first, then the city), and the dotnet-only cores U6-core, U8-core and CV.
- Next: U3 (on U2a's first subset), U6 and U8 when their cores land, U7b when U2a lands, a U2b follow-up lane if U2 closes without it, and U5e once U5 and U7a land.
- CV-U after U7a and U7b (its NPC part after the AI/police wave), once the owner has answered the questions it needs.
- U9 sets up its harness early (including the browser side of the route) and runs acceptance last.

Editor slots (3 since 2026-12-10; see §4.4) are the shared bottleneck. The heavy slot users are U2 (U2a/U2b), U5 and U7a/U7b (imports, look-dev shots, drive smokes), and three slots let all three run at once; U3 is lighter than in the HDRP draft. Lanes U3w, U4, U6-core, U8-core and CV work only through `dotnet test` and take no slot; U6 and U8 need little slot time.

### 6.1 U0 acceptance record (close-out, 2026-12-10)

Evidence: [`docs/evidence/u0/`](evidence/u0/README.md), which holds sanitised `results.json`, `unity-run` and farm records, and screenshot thumbnails. Builds were made from OpenCityUnity `35dbedb` and `fe99e59` (lane `lane/u0-close`). The farm job kinds are in OpenCity `c41bd521`, `49d099d3` and `59b9eee8`.

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | A `unity-editor` job builds a Windows player headless, exit 0, build size logged | **PASS** | Farm job `jmxhb2w7f4ad3` ran `Ci.BuildWindows` in slot s1: exit 0, `Succeeded`. Player 104.6 MB, zip 37.1 MB, report total 1.13 GB with the IL2CPP backup. Published to the broker artifact store as sha256 `7f7660ae2c5f…`. Records: `evidence/u0/unity-run/jmxhb2w7f4ad3.json` and `evidence/u0/farm/jmxhb2w7f4ad3.json` |
| 2 | A `unity-player` job runs that build on this PC and on the 5090: 2560x1440 non-black PNG, ≥ 1,000 frames, GPU p50/p95, System and Gfx memory, all 4 tiers | **PASS** | 5090: farm job `jmxhbelqy826b`. 3080 Ti: local job `jmxhbfdorb86e`. All 8 runs: 1,200 frames, back-buffer PNG 2560x1440 with 100% of pixels lit, GPU p50/p95 present, System and Gfx (DXGI process-local) memory present. The table is in `evidence/u0/README.md` |
| 3 | One EditMode test and one `dotnet test` pass through `unity-run` | **PASS** | `u0editmode1` and `u0warm5`: 5/5 EditMode passed. `u0dotnet1`: 8/8 passed in `tools/dotnet/OpenCity.Smoke.Tests`. Records in `evidence/u0/unity-run/` |
| 4 | Record cold-import time, Library size and warm editor start time | **PASS** | Cold import (first asset refresh on an empty slot) 86.5 s, ready 90.5 s (`u0cold2info`). Library 1.6 GB cold and 4.5 GB after IL2CPP builds. Warm editor start to ready 13.1 to 14.3 s (`u0warm5`, `jmxhae314f1bb`), or about 55 to 100 s when scripts changed and have to recompile |
| 5 | A second job on a warm slot starts in ≤ 90 s | **PASS** | `u0warm5`: request to ready 13.6 s |
| 6 | Release build is IL2CPP | **PASS** | The build report and `results.json` both say `"backend": "IL2CPP"` and `"scriptingBackend": "IL2CPP"`. `Ci.BuildWindows` defaults to IL2CPP, uses Mono only with `--mono`, and fails rather than fall back when MSVC is missing |
| 7 | A tracked dummy under `Assets/AssetStore/` makes the pre-commit check fail | **PASS** | `tools/tests/tools.test.mjs`, "pre-commit hook refuses a tracked dummy file under Assets/AssetStore/" (the real hook in a temp repo) |
| 8 | The slot guard refuses to start with < 50 GB free (simulated) | **PASS** | `evidence/u0/slot-guard.txt` (`--simulate-free-gb=10`, exit 2) and the unit test in `tools/tests/tools.test.mjs` |

**Formal deferrals:**

- **D1. Unity Accelerator** (U0 scope, §4.4). It is not installed.
  - **Reason:** it installs as a Windows service with administrator rights, and that is outside what an agent lane may do on this PC. At the current scale it also has no effect on any acceptance item: a cold import takes 86.5 s and a warm slot is ready in about 14 s.
  - **Replacement:** a warm Library per slot (`C:\UnitySlots\s1..s3`), with new slots seeded by `robocopy /MIR` from a warm slot. The 50 GB free-space guard stays.
  - **Revisit:** when the owner installs the service, or when a cold import passes about 15 minutes (expected with the U1/U2 city import), or when a third slot is added. Whichever comes first is owned by the platform lane.
- **D2. Broker redeploy.** This is not an acceptance item, but it is noted here. The broker on this PC still runs older code that does not know `unity-editor` jobs. That is safe today: `unity-editor` jobs only ever run locally on the licensed PC through `gpu-run`, and the broker only records them. The broker should be redeployed from `master` the next time the farm is restarted; the runners already update themselves from `master`.

Two findings changed the harness:

- The 5090 runner started players with a hidden window, which gave 0 draw calls and void timings. Runners now show `unity-player` windows, and the smoke exits 6 or 7 on such runs.
- Release players have no `Gfx Used Memory` counter, so Gfx memory comes from DXGI.


### 6.2 U1 acceptance record (2026-12-10)

Evidence: [`docs/evidence/u1/`](evidence/u1/README.md). The export is OpenCity `tools/city-export.mjs` at `6a3255b9`, seed 1704, `exportSha256` `347183d5…2de`, pinned in `opencity.lock.json`. The kits are GameSystems `com.gamesystems.core/v0.2.0`, pinned in `kits.lock.json`. The player is IL2CPP, built from lane `lane/u1-city-import` (`u1build3`), and all 12 smokes ran on the 3080 Ti.

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | Export hash stable across 2 runs | **PASS** | Two `--out` runs produced byte-identical trees (112 files) with the same `exportSha256`. `--hash`, the lock and every smoke's `city.json` agree |
| 2 | Anchor round-trip golden, ≤ 1 mm and yaw ≤ 0.01° | **PASS** | 57 anchors in the imported scenes: 0.018 mm worst, 0.000000° worst. The dotnet reader alone, over 72 anchors, gives 0.0036 mm |
| 3 | Top-down screenshot overlays the browser minimap within 0.5 m | **PASS, 4 tiers** | `tools/minimap-compare.mjs` against OpenCity `tools/city-minimap.mjs` at 4 px/m: 111 of 111 kerb-edge runs within 0.5 m, median offset 0.000 m on x and z. Per pixel, 95.3–96.2% are within 0.5 m; the rest is road paint the minimap does not draw |
| 4 | Road widths and storey heights within 2% of the export | **PASS** | Raycasts on the imported colliders. Roads: 608 samples, worst 0.054%. Storeys: 3.900 m on all 8 towers, worst 0.000%. Roofs: 0.28% |
| 5 | Crossing a 768 m rebase: no jump > 1 mm on the player or on Rigidbodies | **PASS, 4 tiers** | PlayMode: body 0.012 mm, player 0.015 mm, resting 0. Player smoke `city-rebase`, a walker driven by real keyboard events: worst 0.111 mm (LOW), resting drift 0, interpolated transform inside its lag window |

**Streaming decision (§3): Build Settings scenes.**

- **Measured:** all 23 tile scenes load in 0.38–0.79 s, 16–34 ms per tile, with no frame over 33 ms in the static routes except one 48 ms frame.
- **Not measured:** Addressable scenes. They would need `com.unity.addressables` in the manifest, a §4.4 change, and they offer no gain at this size.
- **Revisit** at about 100 tiles or a 1 GB player, for content shipped apart from the player, or when APV streaming is turned on (§9).

**§4.4 changes:** the asmdefs of Runtime, Editor and both test assemblies now reference `OpenCity.CityData` and `GameSystems.Core`. The PlayMode tests also reference `Unity.InputSystem`. `ProjectSettings`, `Packages/manifest.json` and the tier Pipeline Assets are unchanged.

**Open, not acceptance items:**

- One 201 ms frame on `rebase-low`, where the streamer loads and unloads in `Update`. It is handed to streaming (0.4).
- The tile scenes live in the gitignored `Assets/OpenCity/Generated` folder. A slot whose copy was pruned by another lane's older `unity-run` re-imports on its next job (about 16 s), because the stamp no longer matches.

### 6.3 U8-core acceptance record (2026-12-10)

The export is OpenCity `tools/mission-export.mjs` at `9e43a27b`: seed 1704, schema `opencity.missions-export.v1`, 4 missions, 22 anchors, and `exportSha256` `b1ae2709…a4df`. The runner is GameSystems `com.gamesystems.missions/v0.1.0` at `df2b100`. It is engine-free C# with `noEngineReferences`, built in the same layout as core, weather and vehicles. Its goldens come from the committed `unity/dotnet/GameSystems.Missions.Tests/Goldens/generate.mjs`.

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | Export hash stable across 2 runs | **PASS** | Two separate processes give the same `exportSha256`, and `--check` accepts the tree. There are 5 tests in `tests/mission-export.test.js`, covering Corner Courier, every `data.js` field, and the anchor rules against `index.js` and `runner.js` |
| 2 | Runner goldens match the JS: objective order, triggers, fail and success, timers, rewards | **PASS, exact** | 58 dotnet tests with tolerance 0 and a worst error of 0. They cover 11 engine scenarios, 1,506 objective cases, 480 failure cases, 32 payouts, and 31 runner runs with 4,904 frames. `check-opencity.mjs` replays the goldens through OpenCity's own runner with 0 differences. Two mutations, `<=` changed to `<` and the 1e-9 hold epsilon dropped, are both caught |
| 3 | No UnityEngine reference | **PASS** | `PackageTests`: the asmdef has `noEngineReferences`, a purity regex runs over Runtime, and the `.meta` GUIDs are md5-stable |
| 4 | Package layout and per-package tag | **PASS** | `com.gamesystems.missions/v0.1.0` is pushed |

**Left for U8:**

- Re-map the anchors onto the imported city. Each export anchor carries its legacy-world position and its nearest named city anchor; for Corner Courier the start and pickup are 0.075 m from `downtown-street`.
- The HUD timer and objective text, and the minimap.
- Pin the kit in `kits.lock.json` with `tools/fetch-kits.mjs --update com.gamesystems.missions/v0.1.0`.
- Copy the export in through the OpenCity tool.

**§4.4 changes:** none. `ProjectSettings`, `Packages/manifest.json` and the tier Pipeline Assets are unchanged.

### 6.4 U2 acceptance record: U2a and U2b on the look stub (2026-12-10)

Evidence: [`docs/evidence/u2/`](evidence/u2/README.md). The player is Mono, built from `lane/u2` at `a43bee7` (unity-run `u2build5`). All 8 smokes (day, and night 1 + wet 1, on 4 tiers) ran on the 3080 Ti through gpu-run at 2560x1440. The scene is the look stub: `tools/look/look-stub.mjs` dumps the browser's own generator at OpenCity `f40eb8d6` (whose `src/` equals the export pin `6a3255b9`) over U1's 12 core tiles. It holds 61 sites, 321 street lamps and 2159 marking decals.

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | Covers 100% of the slice's archetype ids | **PASS** | All 6 ids of the city export are built on every tier: house-real 21, apartment-real 18, parking-garage-real 10, tower-real 8, storefront-row 3, safehouse-garage 1. The route fails (exit 8) on a missing id, and EditMode `StubHasEverySliceArchetypeOfTheCityExport` checks the stub against the export |
| 2 | Chase-cam shots at 6 anchors × 4 tiers | **PASS** | `sheets/day-grid.jpg`, and against the browser's shots of the same anchors and rig: `sheets/compare-<tier>.jpg` |
| 3 | HIGH static-camera GPU p50 ≤ 6 ms on the 3080 Ti | **PASS, 2.46 ms** | p95 2.82 ms. MEDIUM 1.53, LOW 0.90, MINIMAL 0.49 ms. At night 1 + wet 1, HIGH is 2.78 ms |
| 4 | Every material is Shader Graph or URP Lit (lint) | **PASS** | `tools/check-materials.mjs`: 16 materials. The sky is the one listed exception, `Skybox/Procedural`. `tools/look/make-assets.mjs --check` is up to date |
| 5 | Every asset has a ledger entry, and nothing references `Assets/AssetStore/` | **PASS** | `tools/check-asset-ledger.mjs` (37 assets in 9 entries: ambientCG CC0 textures, CC0 generated materials and room renders, MIT Shader Graphs and HLSL, MIT OpenCity trees, stub and sign atlas) and `tools/check-asset-store.mjs` |
| 6 | U2b: every U2a facade uses the facade graph, and items 3–5 still hold | **PASS** | Walls, windows, shop glass and ground use `SG_FacadeWall`, `SG_FacadeGlass`, `SG_ClearGlass` and `SG_Ground`, which carry the interior mapping, night factor (`_OC_Light`) and wet layer (`_OC_Wet`) |
| 7 | U2b: shots at 6 anchors × 4 tiers at night factor 1 and wet factor 1 | **PASS** | `sheets/nightwet-grid.jpg`, and against the browser at hour 0 in rain: `sheets/compare-night-wet-high.jpg` |
| 8 | U1 placement: the look on U1's imported city, not the stub scene | **PASS** | `city/` in the evidence: `--smoke look --city` on CityBoot (player `d5dedac`), day and night 1 + wet 1 on 4 tiers. All 61 site markers on the 12 core tiles get their building (0 missing, all 6 archetypes), the worst 0.504 mm and 0.0004° off the stub's lot. HIGH GPU p50 is 2.21 ms by day and 2.44 ms at night + wet. The shots equal the stub run's at every anchor (`city/sheets/stub-vs-city-*.jpg`). U1's own `city-street` and `city-topdown` still pass on the flat city |

**§4.4 changes (in `e577a17`):** the tier Volume profiles get +0.8 EV post exposure (parity with three.js ACESFilmic at exposure 1.06) and a subtler bloom. The LOW, MEDIUM and HIGH renderers write DBuffer albedo only. `ProjectSettings` and `Packages/manifest.json` are unchanged.

**Follow-up (2026-12-10, `lane/u2` at `bb396dc`, evidence [`docs/evidence/u2/followup/`](evidence/u2/README.md#follow-up-night-parity-ad-panes-light-pools-context-ring-dressing-over-frames-followup)).** The verifier's and the coordinator's defects, each with a browser | before | after sheet at the same anchor:

| # | Item | Status | Evidence |
|---|---|---|---|
| F1 | Night shop glass milky; interiors lit by business hours | **FIXED** | Stub v2 carries the browser's light groups (kind and business hours per site, a group per glass, detail, lit panel, sign and pool). `LightGroups` feeds the shaders a level per group from the night factor and a clock hour (`--hour`). Shop glass is the browser's (opacity 0.42, metallic 0.35). `followup/item1-shop-glass.jpg` |
| F2 | Blown-out white block in the Wren Corner Market window | **FIXED** | The fridge row's lit panel glows by its group like the browser's. `followup/item2-market-window.jpg` |
| F3 | garage-ledger stair core see-through by day, stair door too bright at night | **FIXED** (night); day matches the browser | Ungrouped glass never lights; glass doors are the browser's `glassDoor`. The open view above the door is in the browser's generator too. `followup/item3-garage-stair.jpg` |
| F4 | police-station black rectangle | **FIXED** | It was a shop sign's dark body seen from inside; a lettered sign is now only its street face. `followup/item4-police-sign.jpg` |
| F5 | Bus shelter ad panels black | **FIXED** | The browser's shelter art (`SHELTER_ART`) painted into `panes.png` (ledger entry: MIT, Fira Sans OFL-1.1), map and adverts back-lit. `followup/item5-shelter-panes.jpg` |
| F6 | Forecourt light pools | **FIXED**, dimmer than the browser's | The browser's pools from the stub, additive (`SG_Pool`), by group. `followup/item6-light-pools.jpg` |
| F7 | Dressing about 150 ms per tile; no frame over 33 ms from dressing while walking across tile borders on HIGH | **PASS** | `CityLook` dresses in short steps under a 6 ms budget per frame. Walk on HIGH (9 tile loads, about 10 800 frames): frame p50 / p95 / p99 / max 3.64 / 5.50 / 8.69 / 31.70 ms, 0 frames over 33 ms, at most 9.7 ms of dressing in one frame. A repeat while another lane's editor build ran had 65 slow frames, none from dressing. Before: max 223.8 ms, 7 frames over 33 ms, all from dressing. `followup/smoke/walk-*.results.json` |
| F8 | Dress the 11 context tiles; wide shot, seams | **PASS** for streets; ring buildings left | The stub carries the street layer over the ring and `CityLook` dresses it (23 of 23 tiles). Seams are continuous. `followup/item8-context-ring.jpg` |
| F9 | Fresh-checkout breakages | **FIXED** (`8452716`) | EditMode and node tests green on a fresh worktree: a new worktree of `lane/u2` at `7bd9f24`, fetched cold, passes the six CI steps (node tests 26 of 26) and EditMode 36 of 36 (unity-run `u2ffresh1`) |
| — | City look smoke, day and night + wet, 4 tiers | **PASS** | HIGH GPU p50 2.21 ms by day, 2.43 ms at night + wet (MEDIUM 1.42 / 1.55, LOW 0.84 / 1.01, MINIMAL 0.58 / 0.79). `followup/smoke/summary.json` |

The pavement is unchanged, as asked; it reads grittier than the browser's.

**Pavement decision (2026-12-11):** match the browser's clean pale paving. Parity comes first, so the default paving
uses the browser's tone, brightness and joint pattern, on every tier. Grit, stains and wear return later as a separate,
tier-switchable realism layer (decals or a detail mask, off on MINIMAL) once the parity sign-off is done; they are not
baked into the base paving material. U2 owns the change.

**Follow-up 2 (2026-12-11, `lane/u2` at `26d1ac7`, evidence [`docs/evidence/u2/followup2/`](evidence/u2/README.md#follow-up-2-ring-buildings-sea-and-horizon-lamp-pools-night-tune-dressing-at-import-clouds-followup2)).** IL2CPP player built from `26d1ac7`, 8 static smokes and the HIGH walk on the 3080 Ti through gpu-run at 2560x1440. Each item has a browser | before | after sheet at the same anchors; "before" is the follow-up's player `bb396dc`.

| # | Item | Status | Evidence |
|---|---|---|---|
| F2-1 | Context-ring buildings | **DONE** | The stub carries every ledger site over the whole street area (importer v4): 160 sites placed on the 23 tiles, 0 missing, worst 0.52 mm off (`7df9fd4`). `followup2/f2-item1-ring-buildings.jpg` |
| F2-2 | Sea and coastline: far field export, Shader Graph water per tier, the browser's horizon from the wide anchor by day and night | **DONE** | `tools/look/far-field.mjs` exports the browser's far field (masses, land ring, sea and bay, night lights); `FarField` builds it per tier. `SG_Water`: waves on MEDIUM and HIGH, a calm tilt on LOW, a flat shaded plane on MINIMAL. Builds keep the exponential fog variants (players had no haze before). The haze follows the weather's fog and the camera height like the browser's `applyFarFog`. Wide anchor, browser / after: day horizon band 165,182,194 / 172,189,199, day sea 111,148,158 / 116,152,163, night band 45,41,39 / 46,43,39. `followup2/f2-item2-horizon.jpg` (hour 12 and hour 0) |
| F2-3 | Night lamp pools under every lamp, per-tier strength and draw distance, cheap | **DONE** | Every lamp paints the browser's two pools in one additive batch on every tier; MEDIUM and HIGH hand the lamps near the camera to spot lights and fade the pools in as the spots fade out. Wide anchor's brightest 2%: browser 111,99,81, after 116,109,91 (before 70,72,71). `followup2/f2-item3-lamp-pools.jpg` |
| F2-4 | Tune: wet night ground, plaza upper windows, fridge row, police day glass | **DONE** for the ground, windows and fridge; police glass **partly** | Night skylight is the browser's hemisphere at 0.2 plus its 0.08 ambient, blended in linear: plaza ground 18,20,24 against the browser's 17,18,23 (before 23,27,41, blue). Upper windows 101,82,58 against 89,78,64 (before 147,125,92). Fridge row 99th percentile 189,198,200 against 198,190,178 (before 222,227,229). The police pane view is 100,98,92 against the browser's 89,92,85 (before 104,104,101): still greyer. `followup2/f2-item4-tune.jpg` |
| F2-5 | Bake dressing at import; walking tile borders on HIGH gives 0 frames over 33 ms from dressing, also with a second Unity job running | **PASS** | `CityImporter` v5 bakes each tile's dressing (`LookBaker`); 23 of 23 tiles baked. Walk: 0 frames over 33 ms from dressing when quiet (worst dressing 0.15 ms in a frame), with an EditMode run in another editor (0.19 ms), and with two other Unity jobs (0.98 ms). `followup2/smoke/walk-*.results.json`, `followup2/f2-item5-baked-dressing.jpg` |
| F2-6 | Clouds driven by `com.gamesystems.weather` `CloudCover` | **DONE** | `CloudLayer`: the browser's cloud dome, cover from the weather kit (clear 0.06, rain 0.92), 4 / 3 / 3 / 0 octaves by tier as the browser's; night colours from the browser's `tintSky` and haze glow; the moon dims under cover. `followup2/f2-item6-clouds.jpg` |
| — | City look smoke, day and night + wet, 4 tiers; HIGH static GPU p50 ≤ 6 ms | **PASS, 2.30 / 2.50 ms** | All 8 pass. HIGH p95 2.36 / 2.57; MEDIUM 1.51 / 1.62, LOW 0.87 / 0.90, MINIMAL 0.62 / 0.65 ms (day / night + wet). `followup2/smoke/summary.json` |
| — | Fresh-worktree CI | **PASS** | A new detached worktree of `lane/u2` at `26d1ac7`: the six CI steps (node tests 28 of 28) and EditMode 44 of 44 through unity-run (`umxig276s265b`) |

Calibrated defaults (`a117027`, `26d1ac7`): night fog 80,69,60 (sRGB; URP fogs before the tone mapping, the browser after), night skylight 0.9, lit rooms 1, lit panels 0.6, site glass night glow 0.6, far windows 0.6, sea 0.85, night cloud gain 1.8, day fog 0.68,0.775,0.85. The look route's flags override each one for a run.

**Left (U2 keeps running on `lane/u2`):**

- **Pavement.** Retone the paving to the browser's clean pale look (decision above), then re-shoot the anchor views.
- **Light pools** read dimmer than the browser's under the storefront canopy and at the garage deck. Tune `SG_Pool`'s gain against the browser at hour 0.
- **House pools** glow bright cyan at night; the browser's are dim pale blue. They are the wide anchor's brightest pixels.
- **Police station by day.** The glass and the interior read greyer than the browser's bluish indoor skylight.
- **Night towers and walls.** The downtown towers' lit windows reach about 80% of the browser's (99th percentile 115-125 against 143). The plaza walls and the flats read a little brighter (22,19,17 against 19,15,14). The fridge row is as bright as the browser's but cooler.
- **Tile activation.** One walk had a 79.7 ms frame just before a tile load, with no dressing in it. 0.4 streaming should measure scene activation on its own.
- **Clock hour.** `LightGroups` takes the hour from `CityLook.ClockHour` (the route's `--hour`); the day/night work should drive it.

**Follow-up 3 (2026-12-11, `lane/u2` at `497d632`, evidence [`docs/evidence/u2/followup3/`](evidence/u2/README.md#follow-up-3-lamp-pools-clean-paving-rain-light-levels-police-by-day-minimal-night-sky-walk-spike-followup3)).** IL2CPP player built from `497d632`. The 8 static smokes and a HIGH walk ran on the farm's 5090; the HIGH walk and HIGH day and night + wet ran again on the 3080 Ti. All through gpu-run at 2560x1440. Each item has a browser | before | after sheet on the 4 tiers, by day and at hour 0 in rain. "Before" is follow-up 2's player `26d1ac7`; the browser column is new shots of the same anchors on all 4 tiers (OpenCity `3fd635ec`). Numbers are browser / before / after.

| # | Item | Status | Evidence |
|---|---|---|---|
| F3-1 | Street lamp pools reach the browser's cream pool, wide view not blown out | **DONE** | Near pool share 1.7 on the lit tiers, 2.4 within 50 m on the unlit ones (MINIMAL, LOW); pool gain 2.0. Fixture-yard ground HIGH 169,144,112 / 88,65,43 / 162,146,116, MINIMAL 198,187,156 / 136,127,103 / 192,183,160. Wide view's brightest 2% 121,115,99 / 130,129,114 / 132,124,103. `followup3/f3-item1-lamp-pools.jpg` |
| F3-2 | Pavement retone: clean pale paving, grime a per-tier toggle, off | **DONE**, joints left | The paving is the block's plain colour at roughness 0.93 on every tier (`_OC_Tier.w` 0); grime blends the textured paving back per tier. Plaza by day 205,199,190 / 198,189,174 / 205,196,180, fine grain 0.00 / 6.29 / 0.00. `followup3/f3-item2-pavement.jpg` |
| F3-3 | Rain streaks visible as in the browser, cheap per tier | **DONE** | `RainLayer`: the browser's streaks from the weather kit's budget, one draw, 0 / 342 / 724 / 1316 streaks on MINIMAL / LOW / MEDIUM / HIGH in the smoke's rain. `followup3/f3-item3-rain.jpg` |
| F3-4 | House pools cyan to dim, forecourt pools up, fuel canopy down, island tower faint | **DONE**; one forecourt over | House pools pale, not cyan (mean 94,110,112 / 57,115,126 / 90,115,117). Fuel canopy's brightest 5% 40,43,55 / 157,162,158 / 77,82,81 (its teal sign). Island tower brightest 10% 83,74,68 / 133,114,86 / 80,66,50. Garage-ledger forecourt 16,17,21 / 14,16,19 / 15,16,19; bus-stop-2 overshoots, 35,34,34 / 15,16,19 / 48,46,41. `followup3/f3-item4-light-levels.jpg` |
| F3-5 | Police station by day: bluish glass and interior, not grey haze | **PARTLY** | The glass keeps no day sky reflection: the haze is gone. The interior stays greyer: floor 96,109,118 / 80,85,87 / 87,91,91. The browser lights it with the sky's blue irradiance; URP's trilight ambient has a warm ground colour. `followup3/f3-item5-police-day.jpg` |
| F3-6 | MINIMAL night sky like the browser's, not flat blue | **DONE** | A thin haze band at the horizon over the night skybox, shown brighter than it lights. Top / middle sky 8,15,32 and 12,17,32 / 2,6,15 and 5,11,22 / 6,14,29 and 12,22,38. `followup3/f3-item6-minimal-sky.jpg` |
| F3-7 | 80 ms frame on the HIGH border walk at x 276: cause, fix, 0 frames over 33 ms on 2 walks | **PASS** | Cause: the tile's activation (`EarlyUpdate.UpdatePreloading`, the frame before the load completes) cooked its mesh colliders on the main thread. Fix: `PlayerSettings.bakeCollisionMeshes`. That step at x 276 went from 5.9 ms to 0.9 ms on the 5090; on the 3080 Ti it is 1.9 ms. Walks: 0 frames over 33 ms on `497d632` on the 5090 (max 8.37 ms) and on the 3080 Ti (max 24.05 ms), and on `0bf2bb6` on the 5090 (max 9.20 ms). `followup3/f3-item7-walk.jpg`, `followup3/smoke/walk-*.results.json` |
| — | City look smoke, day and night + wet, 4 tiers; HIGH static GPU p50 under 6 ms | **PASS** | All 8 pass on the 5090: HIGH 0.80 / 0.86 ms, MEDIUM 0.51 / 0.56, LOW 0.27 / 0.28, MINIMAL 0.16 / 0.16 (day / night + wet). On the 3080 Ti, HIGH is 2.23 / 2.42 ms (follow-up 2: 2.30 / 2.50). `followup3/smoke/summary.json` |
| — | EditMode and CI | **PASS** | EditMode 45 of 45 at `497d632` (unity-run `umxiphdul5f54`); the six CI steps (node tests 28 of 28) |

Calibrated defaults (`0bf2bb6`, `497d632`): near pool share 1.7 (2.4 on the unlit tiers within 50 m), pool gain 2.0, house pools 0.15, fuel canopy glow and pools 0.04, site glass day sky reflection 0, far windows 0.2, rain gain 0.6, night sky display 1.8, MINIMAL haze band 0.05 rad, night cloud gain 1.4. The look route's flags override each one for a run.

**Left (after follow-up 3; replaces the list above):**

- **Police station interior by day.** Light it with the sky's irradiance (an ambient probe or a sky-coloured ground term), as the browser's environment map does.
- **Paving joints.** The downtown paving has no joint pattern yet (fine grain 4.83 against the browser's 9.13).
- **Bus-stop-2 forecourt pool** overshoots (48,46,41 against 35,34,34). The garage-ledger's is right, so tune that pool's group, not the gain.
- **Night clouds and MINIMAL horizon.** The rainy HIGH night's clouds read brighter than the browser's (median 54,45,40 against 36,33,38), and MINIMAL's horizon is a little bluer. The night fog colour holds both.
- **House pools** now show fewer pale pixels than the browser's (52 against 673); raise them a little once the wide anchor is re-shot.
- **GPU Resident Drawer dispatcher.** `ObjectDispatcherPostLateUpdate` costs up to 13-21 ms in a frame on the 3080 Ti under other lanes' load. 0.4 streaming should profile it.
- **RainLayer upstream.** Port it into the GameSystems weather kit (`com.gamesystems.weather`) as a generic precipitation layer.
- **OpenCity anchor shots.** `scripts/u2-anchor-shots.mjs` needs a boot wait (a still MINIMAL day scene draws no frames until something wakes the loop). It is a patch in this lane's OpenCity worktree, not committed to OpenCity.
- **Night towers and walls**, **clock hour**: as above.

**Follow-up 4 (2026-12-11, `lane/u2` at `0e42356`, evidence [`docs/evidence/u2/followup4/`](evidence/u2/README.md#follow-up-4-night-pools-police-by-day-night-sky-paving-the-dispatcher-rain-upstream-followup4)).** IL2CPP player built from `0e42356` (`dfa82ea` merged with `origin/main`). The 8 static smokes and a HIGH walk ran on the farm's 5090; HIGH walks ran on the 3080 Ti (GRD on, off, 5 job workers, uncapped). All through gpu-run at 2560x1440. Each look item has a browser | before | after sheet on the 4 tiers; "before" is follow-up 3's player `497d632`, the browser column follow-up 3's shots of the same anchors. Numbers are browser / before / after.

| # | Item | Status | Evidence |
|---|---|---|---|
| F4-1 | Bus-stop-2 night pool like the browser's on 4 tiers, fixture-yard pool kept | **DONE**; MINIMAL a little dark | Pools added in display space (`OCStreetPool`): the near share scales the browser's alpha, the clipped sum bends onto a line to 0.95 at white (no grey ring, no blowout); pool gain 0.85, unlit near share 0.8. Bus-stop-2 ground HIGH 35,34,34 / 48,46,41 / 38,38,36; LOW 44,43,41 / 76,72,62 / 47,46,42; MINIMAL 56,57,55 / 76,72,62 / 47,46,42. Fixture yard HIGH 169,144,112 / 162,146,116 / 163,147,115; LOW 184,170,141 / 192,183,160 / 186,171,138; MINIMAL 198,187,156 / 192,183,160 / 186,171,138. `followup4/f4-item1-pools.jpg` |
| F4-2 | Police station by day: blue interior, neutral glass view, open door | **DONE** on HIGH and MEDIUM; LOW and MINIMAL interior darker | The browser's sky-blue skylight as the day trilight (`LookEnvironment.DaySkylight`), the glass's day glow off (`_OC_Tune4.x` 0), glass doors that open as the viewer nears (`LookDoor`). Floor 96,109,118 / 87,91,91 / 99,107,114, ceiling 128,139,144 / 109,111,110 / 127,136,143, doorway 88,91,94 / 59,62,62 / 91,100,105; the warm cast through the glass (97,91,79) is gone (63,70,70). LOW floor 141,143,140 / 88,92,92 / 99,108,114: the browser draws no shadows on LOW and MINIMAL. `followup4/f4-item2-police-day.jpg` |
| F4-3 | HIGH rainy-night clouds, MINIMAL horizon | **DONE** | Night fog 64,57,55, cloud glow share 0.45, gain 1.2; the night haze fills the gaps between clouds up to 0.1 rad over the horizon (URP fogs no skybox), MINIMAL's band 0.12 rad. Sky median HIGH 36,33,38 / 54,45,40 / 39,32,34; horizon HIGH 40,35,33 / 45,46,46 / 39,36,36, MINIMAL 40,36,35 / 47,45,42 / 42,37,33. `followup4/f4-item3-night-sky.jpg` |
| F4-4 | Downtown paving joints and grain, clean | **DONE**, no change | The browser's downtown sidewalk has no joints and no grit. Plain paving grain 0.07 / 0.03 / 0.07, colour 208,202,193 / 205,196,180 / 206,199,188; the full frame's grain (9.13 / 4.83 / 5.04) is the browser's player, cars and their shadows. `followup4/f4-item4-paving.jpg` |
| F4-5 | Dispatcher spikes: HIGH walks on the 3080 Ti with p99 < 10 ms and no frame over 20 ms | **NOT MET** on the 3080 Ti; met on the 5090 | `ObjectDispatcherPostLateUpdate` waits on the job workers and takes the PC's load. GPU Resident Drawer off does not remove the step and is worse (5090 p99 6.71 against 2.63 ms), so it stays on; 5 job workers (`--job-workers`) did not help. 5090 `0e42356`: p99 2.62, max 10.41, 0 over 20 ms. 3080 Ti: p99 9.05 / max 34.34 (7 frames over 20 ms) in a quiet spell, 21.07 / 67.41 with other lanes busy, 12.41 / 32.11 uncapped. The quiet walk's slow frames: the frame after each tile activation (dispatcher 18-20 ms) and four lone dispatcher frames. `followup4/f4-item5-walk.jpg`, `followup4/smoke/walks.json` |
| F4-6 | RainLayer upstream in the GameSystems weather package | **DONE** | `com.gamesystems.weather` 0.2.0 `PrecipitationLayer` (GameSystems `cf22246`, tag `com.gamesystems.weather/v0.2.0`), fetched through `kits.lock.json`; the look's `RainLayer` and `SG_Rain` removed. Streaks 0 / 342 / 724 / 1316 on MINIMAL / LOW / MEDIUM / HIGH as before. `followup4/f4-item6-rain.jpg` |
| F4-7 | OpenCity anchor-shot boot wait on master | **DONE** | OpenCity `cb033771`: `scripts/u2-anchor-shots.mjs` wakes the render loop while it waits for the boot |
| — | City look smoke, day and night + wet, 4 tiers | **PASS** | All 8 pass on the 5090: HIGH GPU p50 0.80 / 0.86 ms, MEDIUM 0.51 / 0.56, LOW 0.27 / 0.28, MINIMAL 0.16 / 0.16 (day / night + wet). `followup4/smoke/summary.json` |
| — | EditMode and CI | **PASS** | EditMode 49 of 49 at `0e42356` (unity-run `umxj4x8xv4b4a`); the six CI steps (node tests 34 of 34), `fetch-kits --check` 44 files at `cf22246` |

Calibrated defaults (`b159fb8`, `dfa82ea`): street pool gain 0.85 (`_OC_Tune.w`), near pool share 1 (`_OC_Tune2.y`), unlit near pool share 0.8 at level 3, pool ground level 0.2 (`_OC_Tune3.w`), pool knee 0.95 and night haze band 0.1 rad (`_OC_Tune4`), glass day glow 0, night fog 64,57,55, night cloud glow share 0.45 and gain 1.2, MINIMAL haze band 0.12 rad at 0.9, the browser's day skylight. The look route's flags override each one for a run.

**Left (after follow-up 4; replaces the list above):**

- **3080 Ti walk frames over 20 ms.** Taken by the perf lane below; what is left is listed there.
- **Police station interior on LOW and MINIMAL.** The browser draws no shadows there, so its sun reaches the floor through the glass (floor 141 against 99). Match it with the tier's shadow setting or a sunlit floor term.
- **MINIMAL night ambient.** MINIMAL's bus-stop-2 ground reads 47,46,42 against the browser's 56,57,55 (its night ambient is brighter on MINIMAL).
- **Glass doors seen from outside by day.** A site pane keeps no sky term by day (`_OC_Tune3.y` 0, for the clear view from inside), so a glass door with nothing lit behind it reads near black (6,11,19 against the browser's 62,65,65, across the street from the police station).
- **House pools**, **night towers and walls**, **clock hour**: as above.

**Perf lane (2026-12-11, `lane/perf-3080`, evidence [`docs/evidence/perf/`](evidence/perf/README.md)).** HIGH border walks, 2560x1440, through gpu-run. The 3080 Ti walks ran with `--local` on a private desktop, started with no unity-run slot held, and recorded CPU load. The 5090 walks ran on the farm runner. Before is `0e42356`, after is `5a59dca`.

| # | Item | Status | Evidence |
|---|---|---|---|
| P-1 | Profile the dispatcher in a development build | **DONE** | The step itself is 0.00 ms at p99. Follow-up 4's phase table booked the frame end to it: the main thread waiting on the present (`(frame end)` marker, `a62eba6`). The development player recorded the engine markers in every frame (`--markers`, `c1dd770`), p50 / p99: `TransformChangeSystem` 0.14 / 0.33 ms, `CollectInstancesAndTransforms` 0.09 / 0.20, the GPU Resident Drawer 0.22 / 0.38. `DispatchTransformChanges` never ran. Renderer registration costs 0.4-1.0 ms in the frame after each tile activation, and the origin shift 1.1-1.6 ms once. Only the camera, the cloud dome and the rain root move per frame, and no material changes per frame. `README.md`, "What the dispatcher column was" |
| P-2 | Cut the per-frame dispatcher work | **DONE** (the stall was elsewhere) | `CityLook.Adopt` re-ran the whole tier for every tile that streamed in, and with it `RefreshSky` (`DynamicGI.UpdateEnvironment` and a reflection probe render). Now the new tile takes the tier alone (`CityLook.UseTier`), and `walk.skyRefreshes` is 0. `TileRoot.Place` leaves a root that is already in place. Slowest tile-activation frame: 32.5-85.0 → 10.7-19.3 ms on the 3080 Ti, 10.8-11.6 → 5.8-6.1 ms on the 5090. Static flags, a batched rebase or staggered activation would each save under 1 ms. |
| P-3 | 3080 Ti HIGH walk: p99 < 10 ms, 0 frames over 20 ms | **PARTLY MET** | Before (4 walks): p99 7.83-9.49, 37 frames over 20 ms, 28 of them at tile activations. After, 8 walks with light load from other processes (mean 20-33 %): p99 7.42-8.62, 0 frames over 20 ms on 3 of them. The other 5 have 1-4 lone present waits each (17.5-33.9 ms; main thread 2.6-4.4 ms, GPU under 2.6 ms, GPU in P0 throughout). Under heavy load (another lane's editor, 100 % CPU): 78 and 163 frames over 20 ms. `walk-3080ti.jpg`, `walk-3080ti-quiet.jpg`, `walks.json` |
| P-4 | 5090 does not regress | **PASS** | p50 1.42-1.43 → 1.43-1.46 ms, p99 2.59-2.62 → 2.60-2.64; one 22.1 ms present wait in 3 after-walks. `walk-5090.jpg` |
| P-5 | Bus-stop-2 cream pool fan on LOW and MINIMAL | **DONE**, no change | The fan is the browser's own asphalt pool (lamp 195). The browser's parked bus hides it; with OpenCity `bc90925d` `u2-anchor-shots.mjs --ambient off`, the browser shows it on 4 tiers. Fan mean, browser / Unity: LOW 128,117,92 / 139,127,101. The fixture yard is unchanged. `pools-bus-stop-2.jpg` |
| P-6 | 3080 Ti harness | **FOUND** | A leftover guard (`test-cpu-cap.ps1`, pwsh pid 17024, running since 2026-12-06) sets gpu-run trees to Idle on cores 12-15 every 3 s, and players inherit that. Follow-up 4's 3080 Ti walks ran pinned. This lane's `harness/keeper.ps1` gives its own player BelowNormal on all cores. |
| — | EditMode and CI | **PASS** | EditMode 49 of 49 at the lane head, merged with `origin/main` `82bcf2e` (unity-run `umxjg17vkd1d6`). Four checks pass, and node tests 35 of 35. |

**Left (after the perf lane):**

- **One-interval present waits on the 3080 Ti.** Lone frames where the present waits 15-34 ms while the main thread, render thread and GPU are each under 5 ms. They grow with other processes' CPU load, and the 5090 has one too. Walk in a visible window on an idle runner to see whether the private desktop causes them, and check the swap chain's tearing flag.
- **The x -81 tile activation** is followed by a 14.7-16.8 ms present wait on half the light-load walks (frames of 19.0-19.3 ms): no margin under 20 ms.
- **The leftover guard** (pwsh pid 17024) should be stopped by its owner. Until then a 3080 Ti walk needs `harness/keeper.ps1`, or it runs on 4 cores.

### 6.5 U7a acceptance record: player locomotion and foot IK, on the stub scene and in the city (2026-12-10)

Evidence: [`docs/evidence/u7a/`](evidence/u7a/README.md). The player is IL2CPP, built from `lane/u7a-locomotion` at `18fd62b` with `Ci.BuildWindows --no-city` (unity-run `umxhtrefv2891`). All 4 smokes ran on the 3080 Ti through gpu-run at 2560x1440, one at a time. The scene is `LocomotionStub`: a flat grid, a 15 degree ramp up, a plateau, a 25 degree ramp down, and eight 0.18 m by 0.28 m steps up to a landing and eight down.

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | Player-walk smoke with real input on all 4 tiers | **PASS** | `player-walk` drives the player only through Input System device events (`QueueStateEvent` on the keyboard and mouse): walk 1.95, jog 3.00 and sprint 4.55 m/s, a stop, turns in place of 180 and 90 degrees, then the course. Exit 0 on HIGH, MEDIUM, LOW and MINIMAL |
| 2 | Planted-foot world drift during stance ≤ 5 cm, logged in `results.json` | **PASS, worst 3.22 cm** (0 on HIGH and MEDIUM, 3.22 on LOW, 3.01 on MINIMAL) | `contactDrift` follows every contact window (the clip's contact curve says planted, or the foot is pinned while standing), whether the pin holds or not; the route fails (exit 10) above 5 cm. 95 or 96 windows per run; the same windows measured on the pose before IK move up to 37 cm. The pinned-frames measure (`drift`) is 0 on every tier |
| 3 | Walk, jog, sprint, turn in place and stop transitions | **PASS** | Each gait reaches its speed, a turn in place happens on every tier, and the stop and turn shots show the feet back under the hips. PlayMode `PlayerLocomotionTests` (41 cases): the gaits, the turn in place on 4 IK qualities at 60, 15 and 3 fps, a 1/3 s frame walking out of a turn, and long frames over the course at 60 and 240 fps |
| 4 | Slope and stair test on the stub scene | **PASS** | Ramps and stairs on 4 IK qualities at 60 and 30 fps in PlayMode, and the course in every smoke (max y 2.16 m, z 66.5 m) |
| 5 | Chase-cam shots | **PASS** | 14 shots per tier, all read: `smoke/<tier>-shots.jpg` |
| 6 | Compared against the browser build's walking shots | **PASS** | `compare/compare-high.jpg`: the browser's own player, keys and camera on a downtown sidewalk against the Unity HIGH shots. Camera framing, character, clips and speeds match. Differences on purpose: Unity turns in place before walking off (the browser turns the body at once), and Unity adds a jog |
| 7 | Every asset has a licence in the ledger | **PASS** | 3 player entries in `asset-ledger.json` (the CharacterCreator and MakeHuman avatar, the baked clips, the materials and controller), all CC0; `tools/check-asset-ledger.mjs` |

**Measure.** The first drift measure only looked at frames where the foot was pinned, which reads 0 by construction. The contact-window measure found slides of up to 106 cm (a turn in place), 67 cm (a stop) and 47 cm (a long frame). These were fixed with catch-up steps (a pin the pose has left 30 cm behind, or one that needs a straight leg, is lifted in a 0.16 s step, not slid), a standing step for a loose foot, and a pelvis that no longer drops for a foot in the air. On the merged build, the stairs-up screenshot frame (a 0.18 s PNG encode) let a straight-leg step start 6.6 cm short of its pin on MINIMAL. On that last pinned frame the hips now still reach the pin (`3378a7c`), and a PlayMode test with long frames over the course covers it.

**Smoke input and focus.** With the Input System's default background behaviour, a player window that loses the focus to another job's window drops queued device events: a MINIMAL run never moved. The route now sets `backgroundBehavior = IgnoreFocus` and `runInBackground`, and records unfocused frames. U1's `city-rebase` route drives input the same way and has the same exposure.

**Animation Rigging** is not used. The built-in humanoid IK (`OnAnimatorIK`) does the foot placement, and adding the package would be a `Packages/manifest.json` change under §4.4.

**§4.4 changes:** none. `ProjectSettings`, `Packages/manifest.json` and the tier Pipeline Assets are unchanged.

**Follow-up (2026-12-10): the city walk, the stair gait and ramp re-stepping.**

- **Branch and build:** `lane/u7a-locomotion` at `e6b1fa0` (origin/main merged in), built with the city (unity-run `umxi0vsn01caa`).
- **Smokes:** 8, all exit 0, run on the 3080 Ti through gpu-run, headless, one at a time. Six were run twice: five first overlapped another lane's editor build, and the farm first sent one to another machine. The records are the second runs.
- **Evidence:** [`docs/evidence/u7a/followup/`](evidence/u7a/README.md#follow-up-the-city-walk-the-stair-gait-and-ramp-re-stepping-2026-12-10).

| # | Item | Status | Evidence |
|---|---|---|---|
| F1 | City walk: `player-city` on the imported city, from the browser's sidewalk spawn, on the browser walk route; real keys | **PASS** on 4 tiers | Route: kerb down onto the zebra, the crossing, kerb up, sprint, a real stop (under 0.05 m/s, 0.13 s after release), a turn in place, then a walk and stop on the Wren Corner Market plaza. All 12 core tiles are dressed by U2's look. The imported city has no stair flights (its colliders are road, sidewalk, median, building and ground), so the kerbs are its steps |
| F2 | City drift ≤ 5 cm on 4 tiers | **PASS, worst 0.01 cm** | `contactDrift` over 64 contact windows per run. Pins let go 2 times per run (14 on HIGH before), and the one window per run that lets go is the sprint coming to a stand |
| F3 | Browser \| Unity sheet per pose, HUD hidden, browser stop a real stop | **PASS** | `followup/city/sbs-<tier>.jpg`, 18 poses × 4 tiers, all read. The browser capture is `browser-walk-shots.mjs` at OpenCity `9e43a27b`, farm job `jmxhziyiv8eb0`, with HUD, objective and minimap hidden. Its stop waits for speed 0 (0.14–0.20 s), and the position is unchanged at stop-settled. Same place, framing, gait and kerb steps. Different: no parked cars or walkers yet (U6, U7b); the browser camera closes in after a stop; and the turn in place is on purpose |
| F4 | Stair gait tread by tread, up and down | **PASS** | Every foot step on a flight lands on a tread: two treads (0.36 m) per step, one on the first step down and the last step up. The ball lands 16 cm into the 28 cm tread going up and 24 cm going down |
| F5 | Hip-to-foot ≤ 1.0 leg length on stairs, in `results.json` | **PASS, 0.928 up / 0.85 down** | `player.stairs` and per-segment `straightestLeg`. The whole run's straightest stance leg is 0.970–0.975 (on the flat landing) |
| F6 | No toe dipping into step edges | **PASS** | `player.clearance`: heel 0 on both flights, 0 going down. The toe tip reads 1.7–1.8 cm going up with the heel raised (a sole-line artefact that reads 8.8–11.1 cm on the flat walk). The side-on frames show no toe in a riser or nosing |
| F7 | Stairs-down chase shot shows the descent | **PASS** | The camera pitches down from the landing; the player steps down onto the top treads, in view in front of its feet (`followup/stub/<tier>-shots.jpg`) |
| F8 | Sequence sheets (24 frames at 30 fps): ramp up, stairs up, stairs down, turn in place; shuffle judged and fixed | **PASS; stairs-down look left** | `followup/sequences/`, all read. Ramp up, stairs up and the turn step discretely, with no shuffle. Stairs down steps tread by tread but reads crouched, knees bent all the way (left, below). The ramp's rear-foot re-step is fixed by a heel rise before the pin lets go: 0 let-gos at 60 fps in PlayMode. In the smokes 3 to 6 of 10 ramp stances let go, and `letGoLead` puts each 5–9 ms (2 or 3 frames) before the clip's own lift: an early toe-off, not a re-step |
| F9 | Stub smokes still pass | **PASS** | `player-walk` exit 0 on 4 tiers, worst drift 0.00 cm. PlayMode 47 of 47 and EditMode 37 of 37 pass |

Also fixed:

- Shot frames (a PNG encode, 0.17–0.33 s) no longer move the pinned player and put it in a 40 cm crouch in the next shot.
- Over a kerb edge the hips keep their height. They used to dip 8 cm.
- A tapped S finishes its turn in place.

The stub record's three left items are closed: the stair gait (F4–F6), the city walk (F1–F3), and the stairs-down and ramp-down shots, which now show the feet (F7).

**Left (U7b's shared locomotion, or a U7a follow-up):**

- **Ramp let-gos at high frame rates:** 3 to 6 of 10 ramp stances let go 2 or 3 frames before the clip lifts the foot. It does not show; a pin whose clip contact is already falling could wait for the lift instead.
- **Camera parity:** the browser's chase camera closes in on a standing player.

**Follow-up 2 (2026-12-11): walking down stairs, the ramp stride, kerb framing.**

- **Branch and build:** `lane/u7a-locomotion` at `4c48c96` (`3d03cbc` with origin/main merged in), built with the city (unity-run `umxia0a4o1acf`).
- **Smokes:** 8, run through gpu-run, headless, one at a time (7 on the 3080 Ti, city MINIMAL on the 5090). All exit 0. The 3080 Ti shared the PC with other lanes' editor builds, so frame times are not judged.
- **Evidence:** [`docs/evidence/u7a/stairs/`](evidence/u7a/README.md#follow-up-2-walking-down-stairs-ramp-stride-kerb-framing-2026-12-11).
- **Stair clip:** none. The open clips reused here (the browser's walk, run, walk back and strafe) have no stair gait, so the descent is procedural on the walk clip in `FootIK`. There is no new asset and no ledger entry.

| # | Item | Status | Evidence |
|---|---|---|---|
| S1 | Stairs down: the stance leg straightens as the weight comes on (straightest stance leg ≥ 0.95) | **PASS, 0.980 at 60 fps, 0.974 at 30 fps** (0.83 before) | PlayMode pose traces, 4 qualities. The leg lands at 0.96, holds at 0.96–0.98 while the body passes over it, and leaves at 0.87. The hips drop through each swing, one tread per footfall. The trunk leans 9°. `RampsAndStairs` requires ≥ 0.95 |
| S2 | Hip-to-foot ≤ 1.0 leg length on stairs | **PASS on steady frames; up the flight after a long frame, FAIL here and closed in Follow-up 3 (F3-2)** | Planted feet at most 0.980 down and 0.930 up. Swinging feet at most 0.981 down at every frame rate, and 0.950 up at a steady 30 or 60 fps. Up the flight after a long frame they were not: after each 0.33 s hitch, the planned swing reached 1.02–1.04 for 50–80 ms at 60 and at 240 fps (the 240 fps test's 0.34 s stall showed it first), because the `swingReach` clamp covered free feet only. Follow-up 3 keeps every foot in the air in reach: `StairsUpHitch` 0.988–0.990, 0 frames over 1.0. Smokes: stairs hip-to-foot max 0.974–0.978 |
| S3 | Drift ≤ 5 cm | **PASS, worst 0.01 cm** | PlayMode drift cases 0.00 cm on 4 qualities. `StairsTurnBack` (new, turning round mid-flight) 0 cm. Smokes: stub 0.00 cm (106–115 windows), city 0.01 cm (62–66 windows) |
| S4 | Foot over foot against step-to, measured | **Foot over foot kept** | Step-to (`PlayerMotor.stairDownStepTo`, off) makes 17 stances instead of 8. Its median stance's straightest leg is 0.913, against 0.963 foot over foot, and it takes off at down to 0.58. It reads as a cautious gait (`stairs/pose/high-stairs-down-stepto.jpg`) |
| S5 | Ramp up: shorter stride, no lunge | **Stride PASS; the look was partly left, closed in Follow-up 3 (F3-1)** | On the 15° ramp the walk goes from 1.95 to 1.54 m/s, and the stride from 1.62 to 1.44 m. The swing toe now clears the ramp (3.1 cm, was -1.5), and the free leg is at most 1.016 (was 1.073). On the 30 fps sheets, the rear leg no longer goes past straight and the trunk stays upright. **Left:** one double support per stride still looks 6–7 frames long (by eye, both feet are down 39% of the time, against 53% before and 22% on the flat). The landing foot glides at ground level about 4 frames before its contact |
| S6 | Kerb-down sequence shows the step | **PASS** | `stairs/sequences/city-<tier>-kerb-down.jpg`: the side camera aims at the kerb edge. Frames 19–26 show the lead foot stepping off onto the asphalt mid-frame, with the kerb face between the feet. Kerb up, frames 16–23, shows the knee lift onto the paving |
| S7 | 30 fps side-view sequences on HIGH and MINIMAL, judged against normal stair descent | **PASS; ramp double support left (Follow-up 3)** | `stairs/sequences/`, all read, with the reference described in the evidence README. Stairs down: the foot reaches down past the stance foot toe first, the stance leg is near straight as the body passes over it, the trunk leans in, and the head watches the treads. No crouch. Stairs up: a climb with a knee lift and long double support. Ramp: discrete steps, one long double support per stride (S5) |
| S8 | PlayMode and EditMode | **PASS** | PlayMode 56 of 56 at `3d03cbc` (adds `StairsTurnBack` × 8). EditMode 37 of 37 on a tree that differs only in 8 runtime lines of `FootIK.cs`. Records in `stairs/editor/` |
| S9 | `player-walk` and `player-city` on 4 tiers | **PASS, 8 of 8 exit 0** | Farm jobs `jmxic7qb0288f`, `jmxicpt8yb82f`, `jmxicrhhk5ba1`, `jmxicgmac9589` (stub) and `jmxicwlk2a2e4`, `jmxidri6sbd99`, `jmxie1qio8f7e`, `jmxid414h7459` (city). Records and shot sheets in `stairs/stub/` and `stairs/city/` |

Stairs up gained a lean (8.5°, was 0.7°) and a slightly straighter stance (0.929, was 0.91). Its gait is unchanged.

**Left (U7b's shared locomotion, or a U7a follow-up):**

- **Ramp double support by eye** (S5). Keep the landing foot clear of an up-slope until its clip contact begins. *Closed in Follow-up 3 (F3-1).*
- **Stairs up:** the straightest stance leg is 0.93, and double support is long on the two-tread steps. *Follow-up 3 (F3-3).*
- **A planned stair swing after a long frame** reaches 1.02–1.04 of the leg for 50–80 ms after each 0.33 s hitch, at 60 and 240 fps (S2). The `swingReach` clamp covers free feet only. *Closed in Follow-up 3 (F3-2).*
- **Ramp let-gos at high frame rates**, and **camera parity** (the browser's chase camera closes in on a standing player), carried over from the first follow-up.

**Follow-up 3 (2026-12-11): the ramps, stairs up, swings after a hitch.**

- **Branch and build:** `lane/u7a-locomotion` at `9b5bcbc`. Its runtime is `e5c15dc`'s (`9b5bcbc` changes a test only). The player was built from `e5c15dc` with the city (unity-run `umxiye5s2d131`, `win64-5311aca5e5.zip`).
- **Smokes:** 8, run through gpu-run, headless, one at a time, all on the farm's RTX 5090. All exit 0.
- **Evidence:** [`docs/evidence/u7a/followup3/`](evidence/u7a/README.md#follow-up-3-the-ramps-stairs-up-swings-after-a-hitch-2026-12-11).

| # | Item | Status | Evidence |
|---|---|---|---|
| F3-1 | Ramp up: no wide-stance lunge. The landing foot stays clear of the up-slope until its clip contact, double support comes down toward the flat walk's, and the rear leg stays ≤ 1.0 | **PASS** | The landing foot's toe is never under 4 cm over the ramp before it is pinned (3–4 frames before). It holds about 9 cm up until 2 frames before. Both feet look down 27% of the frames, in runs of 3 (39% in runs of 7 and 4 before; the flat walk 25%). The longest leg is 0.983–0.994 at 30, 60 and 240 fps (1.016–1.027 before). 0 of 14 pins let go early, on every quality and frame rate (smokes: 0 of 13). The steps are 0.61 m at the same speed (0.71 m). Sheets: about 4 frames with both feet down per step, the last 2–3 of them the rear foot's toe-off |
| F3-2 | Stairs up: no swing over-reach after a hitch. The reach clamp covers planned stair swings, and a hitch test checks it | **PASS** | `KeepInReach` holds free feet, planned stair swings and catch-up steps within 0.99 of the leg from this frame's hips. `StairsUpHitch` (new, 8 cases): longest leg 0.988 at 60 fps and 0.990 at 240 fps, 0 frames over 1.0 (1.02–1.04 for 50–80 ms before) |
| F3-3 | Stairs up: a straighter stance (toward ≥ 0.95) and a shorter double support | **PASS** | Straightest stance leg 0.971 (0.929 before), median 0.965 (0.916), weakest full stance 0.951 (0.875). `RampsAndStairs` requires ≥ 0.95. Both feet are pinned 1 frame per step (3 before) and on a tread 1–4 frames (4–5). Sheets: the swing foot is carried over its tread and put down, then both feet are down about 4 frames per step (about 9 in follow-up 2). The double support depends on the phase at which the walk reaches the flight (below) |
| F3-4 | Follow-up 2's S2 wording | **DONE** | S2 now says that it passed on steady frames and failed up the flight after a long frame, closed by F3-2 |
| F3-5 | Ramp down 25° (found in this pass: long steps, a rear knee folded past a right angle, the hips climbing onto each stance foot) | **PASS, one look item left** | Shorter steps on slopes (`PlayerMotor.StrideScale`, the clip played faster to match) and a slower walk down steep slopes: 0.42 m steps at 1.04 m/s (0.74 m at 1.68 m/s before). The hips may not climb in the world going down (`FootIK.DownhillHips`). They climb 0.4 cm (6.0 before), and the PlayMode courses fail above 1 cm. Pelvis lowest −18.0 cm (−22.7). Most folded pinned leg 0.64 (0.58). Sheets: short, soft-kneed steps with an upright trunk |
| F3-6 | New script defaults reach the player prefab (found in this pass) | **DONE** | The prefab's import result kept the defaults the scripts had at its last import, so a warm editor slot ran the old values. `Editor/Characters/PlayerPrefabDefaults` reimports it whenever the runtime assembly changes |
| F3-7 | PlayMode and EditMode | **PASS** | PlayMode 64 of 64 at `9b5bcbc` (`umxizqcr6b135`). EditMode 45 of 45 (`umxj09eey9250`). Records in `followup3/editor/` |
| F3-8 | `player-walk` and `player-city` on 4 tiers | **PASS, 8 of 8 exit 0** | Stub: `jmxj09fqk53f5`, `jmxj0ljz78625`, `jmxj0tc91dcab`, `jmxj0e5839962`. City: `jmxj0xlbw34e3`, `jmxj19gkq29d2`, `jmxj1hhyb28c6`, `jmxj156xb5973`. Stairs-up straightest stance leg 0.974–0.975 on every tier (0.889–0.933 before). Ramp up 0 of 13 let go. Drift 0.00 cm (stub) and 0.01 cm (city). Records and shot sheets in `followup3/stub/` and `followup3/city/` |
| F3-9 | 30 fps sequences on HIGH and MINIMAL read naturally: stub stairs up and down, ramp up and down, city kerb | **PASS** | `followup3/sequences/`, read frame by frame in the evidence README |

**Left (U7b's shared locomotion, or a U7a follow-up):**

- **Ramp down 25°:** the rear knee still folds to about 0.65 of the leg (a knee of about 100°) at its toe-off, while the front foot is in the air. With 0.42 m steps the front foot lands about 20 cm lower. Shorter steps would need a gait slower than `walk_slow`, and below it the blend goes toward idle. *Follow-up 4 (F4-1): the rear foot is flat-ish now; the fold is left.*
- **Stairs-up double support depends on the phase at which the walk reaches the flight.** A trial run of this pass that reached it at another phase pinned both feet 3 frames per step. The stance leg's straightness did not change.
- **MINIMAL and LOW toe on ramps** (no foot tilt or ball ray, by tier design), and **camera parity** (the browser's chase camera closes in on a standing player), carried over.
- **The clip's right foot lands toe up** with the heel low. The uphill lift leaves the heel alone for that reason.
- **Crossing paint shows on a low swing foot on HIGH.** The marking decal projectors are 0.3 m deep with no rendering-layer mask (a `LookKit` item, not the gait). *Closed in Follow-up 4 (F4-2).*

**Follow-up 4 (2026-12-12): the rear foot down the ramp, street paint on feet, stairs-down framing, ramp-up double support.**

- **Branch and build:** `lane/u7a-polish`. The player was built from `8d31750` with the city (unity-run `umxjqbyxb9b60`, `win64-96b42926e4.zip`). The lane's first player, `c942a46`, drew no road markings at all (F4-2), so every smoke was run again on `8d31750`.
- **Smokes:** 8, run through gpu-run, headless, one at a time, all on the farm's RTX 5090. All exit 0.
- **Evidence:** [`docs/evidence/u7a/polish/`](evidence/u7a/README.md#follow-up-4-the-rear-foot-down-the-ramp-street-paint-on-feet-stairs-down-framing-ramp-up-double-support-2026-12-12).
- **§4.4 changes:**
  - The LOW, MEDIUM and HIGH renderers turn decal layers on (`DecalRendererFeature` `decalLayers: 1`).
  - `ProjectSettings/TagManager.asset` names rendering layers 1 and 2 `StreetPaint` and `Characters`. URP ignores decal-mask bits that have no name. `ProjectSetup` writes both.
  - `Packages/manifest.json` is unchanged.

| # | Item | Status | Evidence |
|---|---|---|---|
| F4-1 | Ramp down 25°: the rear foot stays flat-ish and planted (it stood on its toes, knee about 0.65) | **PASS for the foot; the knee fold is left** | The pinned rear heel is at most 12.3° over the flat sole (47.6° before; MINIMAL 12.1°, 22.6° before), and the ankle at most 2.9 cm over a flat foot's (5.0 before). Downhill locks settle the ball onto the ramp: the high right ball comes down, and the left ball, 3 cm in the ramp, rises over 3 frames instead of popping up. The most folded pinned leg is 0.648–0.673 (0.643; MINIMAL 0.651, 0.610 before): it folds because the front foot lands 20 cm lower. Contact drift 0.00 cm. `RampsAndStairs` checks the heel (≤ 17°) and the fold (≥ 0.64) on every quality |
| F4-2 | Crossing paint on the swing foot and trouser hem (HIGH) | **PASS** | The marking projectors paint only `StreetPaint`, which only the street ground carries. The player is on `Characters`. Decal layers are on in LOW, MEDIUM and HIGH. The first player drew no markings (the bits had no names in the tag manager); the names fixed it, and the EditMode test checks for them. Crossing sequences on 4 tiers: stripes drawn, shoes and hems clean (`polish/sequences/city-high-crossing-feet.jpg`). LookKit is in OCU, so nothing went upstream |
| F4-3 | Stairs-down camera crops the feet | **PASS** | Sequence frames cover the vertical travel (`PlayerRoute.Sequence`): the whole figure is in all 36 frames on 4 tiers |
| F4-4 | Ramp-up double support, about 5–6 frames | **Checked, kept** | 3 frames with both feet pinned per step at 30 fps; the flat walk has 2–3. By eye it is about 5 (the landing foot within 1 cm before its pin, and the rear toe-off). An early release at the clip's toe-off let 7–8 of 14 pins go and moved planted feet 5.5 cm (over the limit), so it was taken out. The smokes let 0 of 13 go |
| F4-5 | PlayMode and EditMode | **PASS** | PlayMode 64 of 64 (`umxjqc03kd6df`). EditMode 53 of 53 (`umxjpzw2cd2f4`) |
| F4-6 | `player-walk` and `player-city` on 4 tiers | **PASS, 8 of 8 exit 0** | Stub: `jmxjqmabud952`, `jmxjqnmlnee8f`, `jmxjqoyoi9ff6`, `jmxjqqaug7c9c`. City: `jmxjqf9fk8067`, `jmxjqhnpe0d65`, `jmxjqkeki6e38`, `jmxjqlcrpfc7b`. Drift 0.00 cm (stub, 120–121 windows) and 0.01 cm (city, 64). Straightest stance leg on stairs: 0.976–0.977 down, 0.970–0.971 up |
| F4-7 | 30 fps sequences on 4 tiers: ramp up and down, stairs up and down, crossing, kerb down | **PASS** | `polish/sequences/`, 24 sheets, read frame by frame in the evidence README |

**Left (U7b's shared locomotion, or a U7a follow-up):**

- **Ramp down 25°:** the rear knee folds to about 0.65 at its toe-off, from the 20 cm drop to the front foot. The front foot lands on its forefoot, with the heel up to 33–47° for about 5 frames.
- **Ramp-up double support** is 3 pinned frames per step, about 5 by eye.
- **MINIMAL and LOW tilt no feet on ramps** (by tier design), and **camera parity**. Both are carried over.

### 6.6 U5 acceptance record: driving in Unity, Mote, Vireo and Halden in the imported city (2026-12-12)

Evidence: [`docs/evidence/u5/`](evidence/u5/README.md).

- **Build:** an IL2CPP player built from `lane/u5-driving` at `fba549a` with the city (unity-run `u5build02`). GameSystems is pinned at `28a3fea` (`com.gamesystems.vehicles` 0.2.0, `Runtime/Unity`).
- **Smokes:** 7 `car-drive` smokes, run on the RTX 5090 through gpu-run, headless, one at a time:
  - all three cars on HIGH
  - the Mote on MEDIUM, LOW and MINIMAL
  - the Mote on HIGH at night
- **Route:** the browser's `downtown` lap (552.3 m, four corners, from the lane graph), then a 30 mph run into a building wall.
- **Browser reference:** `tools/vehicles/browser-lap.mjs` at OpenCity `b557d566`: the same route, start and driver, with the yard cleared by the `vehicle-crash` fixture.

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | Scripted drive-loop smoke with real input for each car | **PASS, 7 of 7 exit 0** | The driver uses only Input System keyboard events (`QueueStateEvent`: W, S, A, D) toward the lap points, on all 4 tiers and at night. Shots of every run: `smoke/<run>-shots.jpg` |
| 2 | Lap time within 5% of the browser on the same route | **PASS, worst +0.37%** (corrected) | Mote +0.24%, Vireo +0.37%, Halden +0.32% on HIGH. The Halden was first recorded as −1.87% against a browser lap of 75.33 s, but that browser lap had hit two traffic cars. The clean browser lap is 73.68 s (§6.6.1). The Mote is +0.26 to +0.29% on MEDIUM, LOW and MINIMAL. Times in solver ticks ÷ 120 on both sides |
| 3 | No pass-through: contact gap ≤ 2 cm | **PASS, 0.00 cm face, 0.01 cm contact** | Two measures. The deepest chassis-box corner past the wall's face plane, read every tick, is 0.00 cm on all 7 runs. The deepest PhysX `ContactPoint.separation` on the lap and the wall run is at most 0.01 cm. The first run failed at 2.17 cm and was fixed (below) |
| 4 | A 30 mph wall hit dents the car by ≥ 3 cm max vertex displacement, in `results.json`, with before and after shots | **PASS, 61–81 cm** | Approach 13.44–13.46 m/s, impact 12.76–12.87 m/s (browser 12.79–12.83). `route.dent.maxDisplacementM` in each `results.json`: Mote 63.1, Vireo 75.4, Halden 67.3 cm on HIGH. Fixed-camera crops in `dent/<run>-before-after.jpg` |
| 5 | Physics ≤ 2 ms per frame | **PASS, p95 0.36–0.62 ms, max 1.54 ms** | This is the cost of the two 120 Hz ticks in a 60 Hz frame: solver, `Physics.Simulate` and the crash bookkeeping. The PhysX step alone is p95 0.17–0.28 ms. The dent mesh write-back is outside this budget: 16–42 ms once per crumple step (left, below) |
| 6 | Chase camera as the browser's | **PASS** | camera.js drive mode one to one (boom, pivot, pitch, look-ahead, field of view, orbit and recentre). `compare/sbs-high.jpg` and `compare/sbs-minimal.jpg` put the browser's idle, lap-end and wall-hit shots next to Unity's |
| 7 | Head and tail lights: emission plus pooled lights | **PASS** | At night: the tail lamps are lit through the lap, the head lamp emission is on, and one head lamp beam comes from U2's `CityLight` pool (`lamps.beamsOn` 1). See `smoke/mote-night-shots.jpg` |
| 8 | Engine audio (CC0) | **PASS** | `engine-loop.wav` comes from the browser's engine synthesis (`tools/vehicles/engine-audio.mjs`) and has a CC0 entry in the ledger. Gain and rate follow sound/city.js, logged in `route.audio`. Since 2026-12-16 the engine is CC0 recordings layered by rpm (`CarEngineAudio.cs`, `tools/vehicles/engine-recordings.py`, docs/evidence/engine-audio/); `engine-loop.wav` is retired. |
| 9 | Drivable car in the imported city, keyboard or gamepad | **PASS** | `--smoke car-drive --interactive`: keyboard and gamepad (`DrivingInput`, the browser's `drivingControls`); F puts the car back on the road. U5e does the real entry |
| 10 | Timestep chosen and documented | **DONE: 120 Hz, whole scene** | Below and in the evidence README |
| 11 | EditMode tests | **PASS, 57 of 57** | unity-run `u5edit02` at `1365b9a`, which includes `VehicleTests` (car data and models for all 3 cars). The commits after it change the rig's contact handling and the smoke's messages, and the smokes above cover both. GameSystems' solver, tyres and dents match the JS goldens under `dotnet test` |

**Timestep.** The whole PhysX scene steps at 120 Hz, the browser's `FIXED_STEP`, with one solver tick per PhysX step and no sub-stepping. While a player car is enabled, physics runs in `SimulationMode.Script` and `PlayerCar` owns the clock. Each tick runs in the browser's order:

1. The solver.
2. `Physics.Simulate(1/120)`.
3. The crash and dent bookkeeping.

Catch-up is capped at 0.25 s and the model is interpolated. §3's other option (PhysX at 50/60 Hz with the solver sub-stepped 2x) was not needed: two ticks cost at most 1.54 ms. The mode is set from code at runtime.

**Collision.** §3 named continuous-speculative collision. The rig uses `ContinuousDynamic`. In addition, the chassis boxes' contact offset grows with each tick's travel, linear plus the farthest corner's swing (GameSystems `28a3fea`).

That change came from the first Mote run (`jmxjlpb443620`), which failed at 2.17 cm past the wall's face. With the 1 cm default contact offset, the corner that swings in on impact crossed the face before PhysX made the contact.

Contacts inside the offset that carry no impulse are not crashes; the first one that pushes is the onset. The lap times did not change (72.00 s before, 71.98 s after).

**§4.4 changes:** none. `ProjectSettings` (fixed timestep 0.02), `Packages/manifest.json` and the tier Pipeline Assets are unchanged.

**Left (U5e, U6, U8, or a U5 follow-up):**

- **Paint tint:** the GLBs show their own paint, not the browser's per-car paint (Shader User Value, §3).
- **Damage per hit is lower than the browser's:** health after the wall is 0.82–0.85 in Unity and 0.77–0.79 in the browser, at the same impact speed. The crash impulse comes from PhysX's `Collision.impulse`, and the browser derives it from Jolt's contact.
- **The dent mesh write-back costs 16–42 ms once per crumple step,** on the main thread. A Burst job (§3 Deformation) would spread it.
- **Not ported yet:**
  - skid audio
  - the ground pools for cars without a beam
  - a tilt guard after a roll
- **Real car entry** is U5e.
- **No parked cars or traffic in the Unity city yet** (U6).
- **The city export (`6a3255b`) is older than the lap and browser reference (`b557d566`).** They agree on this route.

#### 6.6.1 U5 follow-up record (lane `u5-followup`, 2026-12-12)

Evidence: [`docs/evidence/u5/README.md`, Follow-up](evidence/u5/README.md#follow-up-lane-u5-followup-2026-12-12), records under `docs/evidence/u5/followup/`.

- **Builds:**
  - `55b7b8c` (`win64-55b7b8c278.zip`): all tiers, cars, night, `player-city` and the quiet 3080 Ti runs.
  - `0bb5146`: 2x MSAA.
  - `a8ce083` (`win64-a477a92e98.zip`): 4x MSAA on MINIMAL, headlight pools at twice the opacity.
- **GameSystems `com.gamesystems.vehicles`:**
  - 0.2.1 at `6000acd`: crash onset.
  - 0.3.0 at `c5fd0c5`: async dents, dark lamps, paint.
  - 0.4.0 at `4a984b4`: damage parts.
  - 0.4.1 at `df83587`: chunked uploads.
  - All are tagged `com.gamesystems.vehicles/v<ver>`. GameSystems `main` is at `e8c4b1e`, and `kits.lock.json` pins `df83587`.
- **Main as merged (`e60ded3`):** EditMode 58 of 58 and PlayMode 64 of 64 passed. Its own release build timed out in the editor (the shader compiler lost its connection), so there was no smoke of `main` itself. The lane's builds contain it.
- **Browser reference:** `tools/vehicles/browser-lap.mjs` at OpenCity `483e4de2`, with the yard widened by 12 m. A lap that touches another vehicle is a failed reference.

| # | Finding | Status | Numbers and evidence |
|---|---|---|---|
| 1 | Halden browser lap hit traffic cars | **FIXED** | Yard widened by `--margin` (12 m): 33 cars cleared on HIGH and 17 on MINIMAL, no vehicle impacts. Halden browser lap 73.68 s on HIGH (was 75.33 s) and 73.50 s on MINIMAL (was 74.63 s). The U5 Unity Halden lap (73.92 s) is +0.32%, and this pass's (73.91 s) is +0.30%. §6.6 item 2 is corrected |
| 2 | Crash onset only emitted when the first tick crumples or damages | **FIXED** (vehicles 0.2.1) | `CrashTracker.EndTick` emits the onset regardless; `dotnet test` passes. Every run reports the impact, at 12.79–12.87 m/s |
| 3 | Dent write-back stalls the main thread for 19–82 ms | **FIXED: worst dent frame 1.75 ms on the quiet 3080 Ti** | The crush runs on a worker thread. Uploads use `SetVertexBufferData` ranges of ≤ 8192 vertices within a 2 ms budget per frame, with staging made at prepare time. Quiet RTX 3080 Ti, HIGH, 1440p: the dent worst frame is 1.24 / 0.63 / 1.75 ms (Halden, Mote, Vireo); the 5090 gives 0.37–0.73 ms. The physics per 60 Hz frame is p95 0.83–0.93, p99 1.38–1.57 and **max 2.99–6.66 ms**: one `Physics.Simulate` step of 2.5–6.2 ms, not the dent (open). The whole-frame dt is p50 5.4–5.5, p95 7.9–8.2, p99 9.9–10.1 and max 300–324 ms; the maximum frame is not identified (the 8 shot captures are the likely cause) |
| 4a | Dents look shredded | **FIXED** | Twin back faces in place of `Cull Off` (no lit inner faces). The browser's damage rig is ported (vehicles 0.4.0 `DamageParts`): the bonnet, bumpers, panes and lamps open, crack or fall off. The Halden HIGH parts match the browser's (bonnet and right head lamp off), except that the browser also cracks the windshield and sunroof. The Mote MINIMAL matches it (bonnet open). See `compare/dent-browser-unity-high.jpg` |
| 4b | MINIMAL white dotted seams | **FIXED** | FSR has no AA, so MSAA goes on the FSR tiers: MINIMAL 4x, LOW 2x. 2x still left dashes at MINIMAL's half resolution. With 4x the seams are faint lines, mostly unbroken, like the browser's (`compare/seams-minimal.jpg`). The MINIMAL frame dt p95 on the 5090 is 1.25 ms with no MSAA and 1.28 ms with 4x; it was not measured on low-end hardware |
| 4c | Tail lamps lit in daylight | **FIXED** | Lamp slots outside the lamp nodes are held dark (`darkLamps`: Mote 6, Vireo 2, Halden 0, whose lamps are all lamp nodes). They light at night |
| 4d | Model paint instead of per-car paint | **FIXED** | The browser's spawn paint `#396c6b` goes on the body slots (6 on the Mote and Vireo, 9 on the Halden). It reads lighter under URP lighting (open) |
| 4e | Head lamp beam barely visible at night | **FIXED** | The browser's ground wedge (beams.js) is ported to every tier through `SG_Pool`, at twice the browser's opacity. The mean grey of the road ahead in the idle chase shot (browser / Unity before / now) is 58.0 / 50.7 / 59.5 on HIGH and 63.6 / 55.6 / 64.5 on MINIMAL. The lap shots stay 6–23 levels darker, as does the street around them (`compare/night-browser-unity.jpg`) |
| 5 | Player car on Ignore Raycast | **FIXED** | Layer 8 `Vehicle` (`PhysicsLayers.Vehicle`). Every run reports `body.layer` 8 |

**Re-run of the U5 checks (build `55b7b8c`, RTX 5090, 8 `car-drive` runs plus `player-city`, all exit 0):**

| Check | Result |
|---|---|
| Lap within 5% of the browser | Mote +0.26%, Vireo −0.01%, Halden +0.30% on HIGH. The Mote is +0.34% on MEDIUM and +0.23% on LOW. On MINIMAL it is −1.52%, against a browser lap that scraped static geometry (+0.37% against the HIGH lap). At night it is +0.38% on HIGH and +0.32% on MINIMAL |
| No pass-through | Face 0.00 cm and contact ≤ 0.01 cm on every run |
| Dent ≥ 3 cm | 55.2–80.8 cm on every `55b7b8c` run. **Halden MINIMAL varies:** 2.8 cm with 2 crumple steps on `f920fe4` (exit 10), and the U5 build `fba549a` gives 2.83 cm too. On `a8ce083` it was 32.3 cm with 3 steps (exit 0). That run is not in the U5 record (open) |
| Physics ≤ 2 ms per frame | p95 0.41–0.68 and p99 0.49–0.80 ms. **The maximum is 1.25–2.28 ms, and 5.64 ms on the night MINIMAL run** (one `Physics.Simulate` spike, open) |
| EditMode | 58 of 58 at `a8ce083` (`u5fedit09`) |
| PlayMode | 64 of 64 (`u5fplay04` at `0fefec6`) |

**§4.4 changes:**

- The TagManager names layer 8 `Vehicle` (written by `ProjectSetup`).
- The MINIMAL Pipeline Asset has `m_MSAA` 4 and the LOW one has 2; `ProjectSetup`'s tier table writes both.
- `ProjectSettings` timestep and `Packages/manifest.json` are unchanged.

**Left:**

- Single-frame PhysX `Simulate` spikes above 2 ms.
- The Halden MINIMAL dent stays below 3 cm when only 2 crumple steps fire (pre-existing; the run passes on some runs and fails on others).
- Unity gets 2–3 crumple hits per wall run against the browser's 4, and health ends at 0.825–0.845 against the browser's 0.77–0.79.
- Damage parts differ from the browser's: the Mote loses its windshield, where the browser drops the bumper; the Vireo's bonnet falls off, where it opens in the browser; and Unity cracks no panes.
- The paint reads lighter in Unity.
- The browser's Mote MINIMAL reference lap scraped static geometry.
- `main` at `e60ded3` was not smoked on its own.
- Carried over from U5: skid audio, tilt guard, U5e entry, U6 traffic, and the export lag.

#### 6.6.2 U5 polish record (lane `u5-polish`, 2026-12-12)

Evidence: [`docs/evidence/u5/README.md`, Polish](evidence/u5/README.md#polish-lane-u5-polish-2026-12-12), records under `docs/evidence/u5/polish/`.

- **Main as merged (`928f024`, the U5 follow-up and U8 together):** the IL2CPP release build passed `car-drive` Mote HIGH, `player-city` and `mission-city` HIGH on the RTX 5090. Nothing in the merge broke.
- **Builds:** `5158697` (vehicles 0.5.0), `1105499` (0.5.1), `76ddee9` (0.5.2), `283c643` (0.5.3), `3847a37` (0.5.4, diagnosis only) and `6f06a5c` (0.5.5). The last one gives the p7 records: 4 tiers x 3 cars plus a HIGH re-run on the 5090, and HIGH x 3 on the RTX 3080 Ti.
- **GameSystems `com.gamesystems.vehicles`:**
  - 0.5.1 at `1a74695`: the crash point is the centroid of PhysX's points per chassis box.
  - 0.5.2 at `06b6519`: the box feature, clipped to the other collider.
  - 0.5.3 at `02e2f47`: the face is found by its triangle's bounds.
  - 0.5.4 at `87ec8c5`: the contact face goes into the log.
  - 0.5.5 at `04f5847`: the box feature is clipped to the mesh triangle (Sutherland–Hodgman), and near-equal manifolds count as a tie.
  - 0.5.0 (`d5bdcea`) and all of the above are tagged `com.gamesystems.vehicles/v<ver>` on GameSystems `lane/u5p-vehicles`. `kits.lock.json` pins `04f5847`.
- **Browser reference:** `tools/vehicles/browser-lap.mjs` at OpenCity `fa1938ff`. It flags laps that scrape static geometry and drives them again, and it splits the street prop's reports out of the wall crash.
- **Lane head `f646543` (origin/main with U7b merged in, kits at `04f5847` with vehicles 0.5.5 and crowd 0.3.13):** all six smokes on the 5090 exit 0 (`polish/merged-f646543/`).
  - `car-drive` HIGH: laps 71.97 / 72.82 / 73.80 s and health 0.835 / 0.824 / 0.825 (Mote, Vireo, Halden). `Simulate` max is 0.89–1.11 ms and the clean frame max 10.4–12.8 ms.
  - `car-drive` Halden MINIMAL: dent 8.4 cm, `Simulate` max 0.52 ms.
  - `player-city`: frame p99 3.37 ms. One frame takes 162 ms (158 ms on the GPU). Main at `928f024` had the same single frame (157 ms). The cause is not identified.
  - `mission-city`: Corner Courier passed in 85.7 s, 9 HUD elements, no overlaps, frame max 10.0 ms.

| # | Finding | Status | Numbers and evidence |
|---|---|---|---|
| 1 | Dents show jagged shards and speckle | **PARTLY FIXED** | With the crash point lowered (item 2), the Mote's crush sits on the wing and bumper corner. The bright windshield and wing shards are gone. Light inner faces still show on the Vireo's wing. The browser's crash-mark darkening (the `crumple` attribute and the paint haze) is not ported (`compare/dent-browser-unity-high.jpg`) |
| 2 | Damage parts differ from the browser's | **PARTLY FIXED** | Crash point y (browser / Unity 0.5.0 / 0.5.5): Mote 0.989 / 1.149 / 1.013, Vireo 0.810 / 1.028 / 0.931, Halden 1.079 / 1.188 / 1.022–1.069. The Mote keeps its windshield on every 0.5.5 run. The Halden HIGH parts match (bonnet and right head lamp off). The missing front bumpers come from a street prop that Unity does not collide with. **Open:** the Vireo's bonnet comes off instead of opening, and Unity cracks no windshield or sunroof |
| 3 | Faint seam dashes on MINIMAL | **FIXED** | MINIMAL keeps the browser's pixel budget: render scale 0.616 at 1440p, with 4x MSAA. No dashes show at 1:1 in the p7 idle shot (`compare/seams-minimal.jpg`) |
| 4 | `Physics.Simulate` spikes of 2.5–6.7 ms | **5090: met on 44 of 46 runs. 3080 Ti: p99 met, on a loaded machine** | 5090, 46 runs: p99 0.20–0.58 ms. The max is 0.56–1.63 ms, except single steps of 2.36 ms (0.5.3 Halden HIGH) and 3.28 ms (p7 Mote HIGH, on a run with doubled frame times; its re-run gives 1.02 ms). RTX 3080 Ti, HIGH: p99 0.77 / 1.11 / 1.11 ms, but max 10.47 / 5.10 / 7.20 ms (Mote, Vireo, Halden). That machine was running a game and browsers, with the GPU at 36–69% load, and its clean frame max was 23–45 ms. The spikes are mid-lap steps with no contact, no GC and no dent work |
| 5 | Unexplained whole-frame max of 160–400 ms | **EXPLAINED** | Every such frame is a screenshot capture, tagged `shot:<name>+gc` in `attribution.worstFrames`. `physics.frameDtMs` now leaves out the 7 capture and teleport frames, and `frameDtRawMs` keeps them all. On the 5090 the clean frame max is 6.5–14.3 ms. **Open:** one untagged 113–122 ms frame on Halden LOW, in every build |
| 6 | Fewer crumple hits, and health above the browser's | **ALIGNED** | The browser's car clips a street prop on the wall run: 2 of its 4 hits and 0.042–0.046 health. Health from the wall alone (browser / Unity 0.5.5): 0.817–0.833 / 0.824–0.845. Unity gets 2–4 hits, the browser 3–4. **Open:** street-prop colliders |
| 7 | Browser reference laps scrape geometry | **FIXED** | `run.scrapes` flags them and the lap is driven again. The Mote and Vireo MINIMAL laps were re-run clean. Every reference in `polish/browser/` has no scrapes |
| 8 | `unity-run` build timeout too short | **FIXED** | Build jobs default to a 180-minute editor timeout (`f2b8fb6`) |

**Re-run of the U5 checks (build `6f06a5c`, 5090, 4 tiers x 3 cars, all exit 0):**

| Check | Result |
|---|---|
| Lap within 5% of the browser | HIGH: Mote +0.21%, Vireo +0.44%, Halden +0.31%. MINIMAL: Mote +0.25%, Vireo −0.22%, Halden −0.54% |
| Dent ≥ 3 cm | 9.1–79.9 cm on every run. Halden MINIMAL is 9.1 cm; it was 2.6 cm on `5158697` |
| Physics ≤ 2 ms per step | `Simulate` max 0.76–1.63 ms on 11 of 12 runs, and 3.28 ms on Mote HIGH (re-run 1.02 ms) |
| EditMode | 77 of 77 at `f646543` (`u5pedit09`) |
| PlayMode | 70 of 70 at `f646543` (`u5pplay09`) |

**§4.4 changes:** none. The timestep, `Packages/manifest.json`, layers and the pipeline assets are unchanged. `kits.lock.json` moves to GameSystems `04f5847`.

**Left:**

- Street props have no colliders in Unity. In the browser the prop costs 0.04 health and 2 dent hits, and it drops the Mote's and Vireo's front bumpers.
- The Vireo's bonnet comes off where the browser's opens. Unity cracks no windshield or sunroof. Unity's crumple runs over three ticks, where Jolt's runs in one.
- The crash-mark darkening (crumple.js's `crumple` attribute and the paint haze) needs a change to the paint Shader Graph.
- One untagged 113–122 ms frame on Halden LOW, and one 157–162 ms frame on `player-city` HIGH (the route has no frame tags).
- Single `Simulate` steps of 2.4–3.3 ms on 2 of 46 runs on the 5090. A quiet 3080 Ti run is still to do (the loaded run gives p99 0.77–1.11 ms and max 5.1–10.5 ms).
- The paint reads lighter in Unity.
- Carried over from U5: skid audio, tilt guard, U5e entry, U6 traffic, and the export lag.

#### 6.6.3 U5 polish 2 record (lane `u5-polish2`, 2026-12-13)

Evidence: [`docs/evidence/u5/README.md`, Polish 2](evidence/u5/README.md#polish-2-lane-u5-polish2-2026-12-13), records under `docs/evidence/u5/polish2/`.

- **Builds:** `ef62a29` and `4ac4a95` (vehicles 0.6.0), `a9a4325` (0.6.1) and `d452b8c` (0.6.2, zip `win64-5add7ba289`). The last gives the p3 records: 4 tiers x 3 cars on the RTX 5090, and two 7-lap Vireo MEDIUM timing runs.
- **GameSystems `com.gamesystems.vehicles`** on `lane/u5p2-vehicles`:
  - 0.6.0 at `94383d6` (README row `3d28cea`): contacts out of the step, mesh views cached, Jolt's crash estimate with its delta-v cap, crash marks.
  - 0.6.1 at `0e99395`: one estimate per merged manifold, as Jolt's manifold reduction.
  - 0.6.2 at `2211005`: a crash's later ticks leave out what PhysX's speculative contact let through.
  - Tagged `com.gamesystems.vehicles/v0.6.0`, `v0.6.1` and `v0.6.2`. `kits.lock.json` pinned `2211005` on the lane; on main it pins GameSystems main `691f28d`, which merged it (see the verify note below).
- **Browser reference:** OpenCity master's `browser-lap`, one record per tier (`polish2/browser/`), each with the street-prop hit and the wall crumple split out.
- **New tools:** `car-drive --laps N` (pooled PhysX step timing) and `--prop-replay` (the browser's prop hit replayed before the wall), `tools/vehicles/lap-props.mjs`, `tools/vehicles/crumple-sim.mjs` (the browser's crumple offline on a slice car), and the bumper split in `tools/vehicles/rig/` run by `fetch-vehicles`.

| # | Finding | Status | Numbers and evidence |
|---|---|---|---|
| 1 | `Simulate` spike of 14.5 ms at wall-contact onset | **FIXED** (cause); "no step above 2 ms" holds on the 5090 only, see the verify note | 0.6.0 copies the contact in `OnCollisionEnter/Stay` and reports it after the step, and reads mesh colliders through cached `AcquireReadOnlyMeshData` views (0.5.5 cast a ray and opened the tile's mesh per contact, inside the step). On the 0.6.2 build, 26 laps on the 5090 (two 7-lap Vireo MEDIUM runs and 4 tiers x 3 cars), 264,117 steps: `Simulate` p99 0.21–0.38 ms, max 1.07 ms, **no step above 2 ms**. The wall-onset step takes 0.62 ms, and its contact report 0.45 ms after the step. Over all 48 laps of 0.6.x, one step reaches 2.98 ms (0.6.0 Vireo HIGH): mid-lap, no contact, 1.0 ms of main-thread CPU, a preempted thread |
| 2 | Dent shape: Vireo wing spike, Mote pale shards | **Vireo FIXED; light shards on all three cars at HIGH** | The Vireo spike was the bumper fused into the body; the Unity import now splits it as OpenCity's sync does (`compare/vireo-medium-bumper-split.jpg`). Sheets for 4 tiers x 3 cars in `compare/dent-<tier>.jpg`, 1:1 crops in `compare/crop-<car>-<tier>.jpg`. The Mote's crushed wing darkens now, but some light inner faces still show at its edge |
| 3 | Crash-mark darkening not ported | **PARTIAL** (darker than main, not browser-level) | `SG_CarPaint` with `OpenCityCarPaint.hlsl` reads crumple.js's marks from a `TexCoord3` stream that `DentBinding` uploads with the dent. Every wear material uses the graph on every tier. The HIGH and MEDIUM crushes are clearly darker than on main, but mostly stay paint-coloured where the browser's are near-black; the 8–18 cm LOW and MINIMAL dents leave little to darken |
| 4 | Damage parts differ: Vireo bonnet falls off, no cracked glass | **Halden and glass FIXED, Mote mostly, Vireo bonnet OPEN** | One wall crumple per hit now (0.6.0 delta-v cap, 0.6.1 manifold reduction, 0.6.2 speculative allowance), and `--prop-replay` adds the browser's prop hit. Halden parts match on all 4 tiers, windshield and sunroof cracked. The Vireo's windshield cracks on all 4 (it has no sunroof). Mote parts match on MEDIUM, LOW and MINIMAL; on HIGH they flip from run to run (the front bumper hangs open in the p3 record and came off, as in the browser, in the verify run). **Open:** the Vireo's bonnet comes off on all 4 tiers. Unity's crash point is 0.924–0.933 m high, Jolt's 0.810, and the bonnet's crush goes from 0 to 0.65 between 0.915 and 0.92 (`sim/vireo-medium-crash-y-sweep.json`) |
| 5 | Untagged long frame on Halden LOW | **NARROWED, not fixed** | 119.6 ms (Halden LOW) and 113.6 ms (Vireo HIGH), both in the wall run: 111–118 ms of present wait, main thread 3.5–4.5 ms, render thread and GPU about 1 ms or less, with 355–397 ms of process CPU in the frame. It fits a driver compiling pipeline states on its own threads, probably for the damaged look; not confirmed. A `GraphicsStateCollection` prewarm is the next step |

**Re-run of the U5 checks (build `win64-5add7ba289`, 5090, 4 tiers x 3 cars, all exit 0):**

| Check | Result |
|---|---|
| Lap within 5% of the browser | −0.01% to +0.39% on all 12 runs |
| Dent ≥ 3 cm | 8.4–74.8 cm on every run |
| Physics ≤ 2 ms per step | 5090: `Simulate` max 0.45–0.94 ms on the 12 runs, and 0.69–1.07 ms over the 14 laps of the two 7-lap runs. Shared 3080 Ti: 68 of 354,612 steps above 2 ms, all host stalls. Whole physics ticks reach 3.0–3.6 ms (verify note) |
| One wall crumple per hit, as in the browser | 12 of 12 (wall delta-v 11.94–12.29 m/s; browser 12.36–12.58) |
| Parts as in the browser | Halden 4 of 4, Mote 3 of 4, Vireo 0 of 4 (the bonnet) |
| EditMode | 78 of 78 (`umxla5xj64167`) |
| PlayMode | 76 of 76 (`umxla7h8r9d84`) |
| `node --test --test-concurrency=3 tools/tests/*.test.mjs` | 36 of 36 |
| GameSystems `GameSystems.Vehicles.Tests` (`dotnet test`, `2211005`) | 61 of 61 |

**§4.4 changes:** none. The timestep, `Packages/manifest.json`, layers and the pipeline assets are unchanged. `kits.lock.json` moves to GameSystems `2211005`, and `vehicles.lock.json` pins the bumper-split car files.

**Left:**

- The Vireo's bonnet comes off where the browser's opens (HIGH) or stays shut: Unity's crash point lands 0.11 m higher than Jolt's.
- Mote HIGH: light inner faces at the crushed wing edge, and its front bumper hangs open. Its wall delta-v is 11.94 m/s against the browser's 12.36.
- Street props have no physics in Unity. `--prop-replay` replays the browser's hit for the test; the live game has none.
- The 111–118 ms present-wait frames in the wall run: pipeline-state prewarm is to do.
- Unity's health is 0.9–2.9% above the browser's. Cracked glass reads more strongly than in the browser.
- `SG_CarPaint` and the bumper split belong upstream in GameSystems. The clearcoat is not ported. GameSystems main took `2211005` at the merge (`691f28d`).
- Light dashed seam lines: strong on Halden MEDIUM and the Mote at MINIMAL (pre-existing; the previous lane's Halden MEDIUM shot has them). Light inner shards at the crushed corner on all three cars at HIGH.
- The player quit crash in `D3D12Core.dll` seen twice in the verify (not reproduced in a 6 + 6 A/B, see below).
- `unity-run` ran with `--min-free-gb=36`; C: had about 40 GB free.

**Verify and merge (2026-12-13).** The verify of `0c8e757` came back PARTIAL; these corrections replace the claims above where they differ.

- **Item 1, "no step above 2 ms":** holds on the 5090 runs above. On the RTX 3080 Ti (35 laps, 354,612 steps; the 5090 had lost its D3D12 device and ran on the Basic Render Driver) 68 steps took over 2 ms (max 123 ms) and 440 over 1 ms. None of them had a contact or a touching pair, and all had main-thread CPU of 0.45 ms or less, so they are host stalls on a shared PC, not the wall contact. Contact work max 2.08 ms, after the step. Whole physics ticks (`physics.tickMs`, contact work included) reach 3.0 to 3.6 ms on both machines.
- **Item 2, dent shape:** the Vireo spike is gone. Light inner shards at the crushed corner show on Mote, Vireo and Halden HIGH, not only the Mote. Light dashed seam lines are strong on Halden MEDIUM (and the Mote at MINIMAL); they were already in the previous lane's Halden MEDIUM shot.
- **Item 3, crash marks:** PARTIAL, not FIXED. The crush is clearly darker than on main, but at 1:1 the crushed metal stays mostly paint-coloured with highlights where the browser's is near-black (HIGH, MEDIUM).
- **Item 4, parts:** Mote HIGH flips from run to run (the verify run detached the bumper as the browser does). Vireo crash height 0.924 to 0.953 m against the browser's 0.810.
- **Quit crash:** the verify saw 2 of 12 players crash with an access violation in `D3D12Core.dll` / `nvwgf2umx.dll` after `[smoke] pass` (Vireo LOW, Vireo MINIMAL). A/B on the 3080 Ti before the merge, Vireo LOW `car-drive --prop-replay`, gpu-run `--local`, one run per job: main's build `win64-3c2dc0b86d` 6 of 6 exit 0, this lane's `win64-0c8e7577c8` 6 of 6 exit 0, no dump on either (jobs `jmxlgnvso56ee` ... `jmxlhbvhkeaa2`). Not reproduced and not blamed on the lane; it stays an open item.
- **Merge:** GameSystems `lane/u5p2-vehicles` was merged into GS main (`691f28d`, after traffic 0.2.1 at `85dff71`; a one-row README conflict), and OCU main pins `691f28d` for every kit (vehicles 0.6.2, traffic 0.2.1, crowd 0.3.13).

---

### 6.8 U7b acceptance record: the crowd, near, mid and far on the sidewalk graph (2026-12-11)

Evidence: [`docs/evidence/u7b/`](evidence/u7b/README.md). The player is IL2CPP, built from `lane/u7b-crowd` at `bccc5f5` (origin/main merged in at `a23ad7b`) with `Ci.BuildWindows` (unity-run `umxij105raedc`). Smokes ran through gpu-run at 2560x1440, one at a time. The four tiers, the HIGH repeats and the A/B runs ran on the RTX 5090 box (Ryzen 9 9950X3D). The RTX 3080 Ti box (Ryzen 7 5700G), which §3.1's budgets are written for, ran HIGH only. Other lanes shared it, so its numbers are not a quiet bench. The lane stays unmerged until items 2 and 9 pass on that box. The engine-free core is GameSystems `com.gamesystems.crowd` 0.2.0, with the kits pinned at `5cfde58`.

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | Visible walkers per tier hit the §3.1 counts | **PASS** | Settled windows at both anchors: HIGH 1858 of 1860 (min 1855), MEDIUM 1038–1039 of 1040, LOW 420–424 of 425, MINIMAL 275 of 275 on the 5090. The shared 3080 Ti box at HIGH: 1857 to 1858 of 1860 (min 1850). The route fails below a 95% mean or a 90% minimum. Ten-minute soak (`soak.txt`): means at least 97.8% of the cap at the plaza and downtown, minimums at least 92.4% |
| 2 | Crowd CPU ≤ 3 ms on HIGH (main thread, crowd on minus crowd paused and hidden) | **Not met.** PASS on the 5090; 5.1 to 5.3 ms on the shared 3080 Ti box | 5090, three runs, median: downtown 2.67 ms (2.63 to 2.72), plaza 2.41 ms (2.23 to 2.53). The windows run without the drift logs, as shipped. The 3080 Ti box, with no editor slot held but shared with other lanes: downtown 5.29, plaza 4.69 ms (`l13a-high`). The crowd's own scripts are 2.45 ms of that; the rest is the near rigs' Animators and skinning. Not a quiet bench, but a quiet one will very likely still be over 3 ms (Left) |
| 3 | Zero walkers in roads outside crossings over 10 minutes | **PASS** | Soak: ten simulated minutes per tier at 60 fps (plaza, downtown, midrise and the drives between): 0 in a carriageway outside a crossing, 0 in a solid and 0 off their walk strip, over 8.2 million walker checks. Smokes: 0 of 147,710,745 checks (every walker, every frame) |
| 4 | Browser pedestrians ported to engine-free C#, goldens against the JS | **PASS** | `com.gamesystems.crowd` 0.2.0. `Runtime/Core` has no UnityEngine reference. 21 tests pass at `5cfde58`. Unit goldens against the JS modules' own output (`Goldens/generate.mjs`): the walk graph, sidewalk motion, steering, spawn picks, itineraries and escape paths, and districts. Whole-crowd scenarios at 60 fps on a scripted observer route, every slot compared at each snapshot. The seeded looks, and behaviour tests |
| 5 | Near walkers are full rigs with U7a foot IK; mid cheaper; far instanced | **PASS, with two departures from §3** | Near: the eight CharacterCreator casts on the player's Animator controller and `FootIK` (the tier's quality for the nearest, Minimal beyond), ten skinned meshes merged into two. Mid: instanced figures baked per cast from a finer Mesh LOD level, not a lower-rate Animator: rigs in the mid band cost 1.3–1.7 ms more on HIGH (`runs/b7-*`). Far: instanced baked pose meshes, not a VAT shader. Both bands draw one tint buffer a frame |
| 6 | Characters from the CharacterCreator pipeline, licences in the ledger | **PASS** | The browser's eight `PEDESTRIAN_CAST` rigs from CharacterCreator `dc664c07` (MIT) with MakeHuman CC0 assets, two CC0 ledger entries; `tools/check-asset-ledger.mjs` passes (217 assets) |
| 7 | Real-input chase-cam smokes on all 4 tiers through the plaza and downtown | **PASS** | `player-crowd` with Input System keys and mouse: downtown, a look round, a walk over the zebra and a stop, then the Wren Corner Market plaza and the same again. Exit 0 on all 4 tiers (5090), all shots read |
| 8 | Browser \| Unity sheets at the same anchors and hours | **PASS** | `sbs/sbs-<tier>.jpg`, nine poses a tier at noon. The browser draws at most 40 walkers, Unity the §3.1 bands. No parked cars in Unity yet (U6) |
| 9 | Frame-time budget per tier | **PASS on the 5090; HIGH not met on the shared 3080 Ti box** | 5090, whole runs, frame p50 / p95 and GPU p50: HIGH 4.35 / 6.13 and 1.62 ms, MEDIUM 3.70 / 4.98 and 0.87, LOW 2.50 / 3.41 and 0.45, MINIMAL 1.78 / 2.54 and 0.23; main p95 at most 5.42, render p95 at most 2.21 ms. The shared 3080 Ti box at HIGH (`l13a-high`): frame p50 / p95 17.74 / 37.69, main p50 11.66, render p50 6.33, GPU p50 3.94 ms. The GPU is inside 9 ms; frame p95 and the main thread are over. The lower tiers were not run there |
| 10 | No walkers through walls, props or shelters | **PASS** (walker centres) | 0 walkers inside a solid's box (trees, lamps, poles, hydrants, bins, benches, the shelter, kiosk and bollards) in the soak and the smokes; the walk graph keeps them off building walls. The check is the centre point, so a shoulder can still graze a trunk (left) |
| 11 | No feet sliding on near walkers | **PASS, worst 0.01 cm** | Every near walker's contact window (U7a's measure): 62,013 windows over all 19 runs, 0 over 5 cm. The same windows on the pose before IK move up to 62 cm. Sequences at 30 fps on every tier show planted heels and a clean toe-off |

**The CPU work.** With rigs in both bands and GPU skinning on, HIGH started at 7.6 ms (downtown) on the 5090. These changes brought it to 2.67 ms:

- Players skin on the GPU, batched. §4.4 change, `8bb6835`: Unity 6 rewrites `gpuSkinning` from `meshDeformation`, so every player skinned on the CPU. That ran HIGH at about 1 fps.
- The mid band is instanced figures, not rigs.
- One tint buffer a frame.
- Foot IK without per-loop arrays, and its drift logs only in a smoke.
- Each rig's ten skinned meshes merged into two: 4.07–4.58 down to 3.04–3.33 ms.
- Near rigs that no camera drew skip their pose and their IK.

**§4.4 changes:** `ProjectSettings.asset` `gpuSkinning: 1`, `meshDeformation: 2` (GPU, batched), set by `ProjectSetup`. `Packages/manifest.json` and the tier Pipeline Assets are unchanged.

**Shared with U7a:**

- `FootIK` reads its body through `ILocomotionBody`, which `PlayerMotor` and `CrowdBody` implement. `StairStepTo` is included.
- It keeps one `feet` array.
- It has a `measure` flag. On by default; off keeps the drift logs out of the late update.
- It counts its main-thread ticks for the crowd's pace log.

The player's behaviour is unchanged. PlayMode passes 56 of 56 (`editor/playmode.txt`). EditMode passes 44 of 44 (`editor/editmode.txt`).

**Left** (follow-up 1 below takes these on):

- **Crowd CPU on the 3080 Ti box (item 2 not met there).** A quiet HIGH bench on that box (nothing else running, GPU clocks checked), then the lower tiers there. As measured on the shared box the crowd adds 5.1 to 5.3 ms downtown. Its own scripts are 2.45 ms of that (director 2.16, the IK pass 0.29); the rest is the 60 near rigs' Animators, skinning and culling. On that box the 5700G ran the crowd's scripts 2.4 times as slowly as the 9950X3D, so a quiet run will very likely still be over 3 ms. Next: the director's figure loop as a Burst job; one instanced draw per cast with a pose index; mid and far batches culled per cell rather than one bounds round the draw radius; a development-player profile of the Animator and skinning sync.
- **HIGH frame time on the 3080 Ti box:** frame p95 37.7 ms and main p50 11.7 ms as measured on the shared box (budget 16.6 and 10); GPU p50 3.94 ms is inside 9 ms. Re-measure quietly with the item above.
- Walkers keep the browser's 0.7 m separation, so shoulders brush in a crowd.
- The solid audit checks the walker's centre point, so a shoulder can graze a trunk or a pole.
- Cast 7's trenchcoat hem flares at full stride.
- Two departures from §3: the mid band is instanced figures, not a lower-rate Animator, and the far band is baked pose meshes, not VAT (item 5); the coordinator accepted both on 2026-12-11 (§3).
- No parked cars yet (U6); the browser sheets show them.
- Off-screen near rigs skip the IK, so they are not drift-measured; they re-plant when a camera draws them again.

#### U7b follow-up 1 (2026-12-11): crowd cost, bodies kept apart, the near gait, the coat

Evidence: [`docs/evidence/u7b/followup1/`](evidence/u7b/README.md#follow-up-1-2026-12-11). Build 13 is the IL2CPP player from `lane/u7b-crowd` at `358dc34` (unity-run `umxjgblv39938`, `win64-358dc346db.zip`) on GameSystems `com.gamesystems.crowd` 0.3.10, with the kits pinned at `6e679fa`. Smokes ran one at a time through gpu-run at 2560x1440. The RTX 5090 box (released to this lane) ran the four tiers three times: `n13`, `n13off` (steer off) and `n13b`. The RTX 3080 Ti box ran the four tiers once (`t13`) through `gpu-run --local` on the private desktop. Mint has no numbers: it is a Linux runner, and the player is a Windows IL2CPP build.

**Conditions on the 3080 Ti box.** Each tier started only after unity-run showed no editor slot held, and `nvidia-smi` was sampled every 2 s (`runs/gpu-t13-<tier>.csv`). The owner was working on the box, and the GPU did not hold P0/P2 during the runs:

| Tier | P0 | P3 | P5 | P8 |
|---|---|---|---|---|
| HIGH | 8 | 23 | 4 | 3 |
| MEDIUM | 2 | 21 | 10 | 4 |
| LOW | 2 | 2 | 23 | 10 |
| MINIMAL | 2 | 0 | 12 | 21 |

MINIMAL's median frame there was 13.4 ms, against 1.56 ms on the 5090. The crowd's cost windows dropped more frames for invalid timings than they kept. These numbers show the box as it was during the runs. They are not a quiet bench.

| # | Item | 5090 (n13; n13b and n13off where noted) | 3080 Ti (t13) |
|---|---|---|---|
| 1 | Visible walkers per tier | **PASS.** Settled means at downtown and the plaza: HIGH 1857–1858 of 1860 (min 1853), MEDIUM 1038–1039 of 1040 (min 1034), LOW 421–424 of 425 (min 418), MINIMAL 274–275 of 275 (min 272) | **PASS.** HIGH 1857–1858 (min 1854), MEDIUM 1038 (min 1034), LOW 422–423 (min 420), MINIMAL 273–275 (min 271) |
| 2 | Crowd CPU ≤ 3 ms on HIGH | **PASS.** Downtown 2.76, 2.51 and 2.66 ms; plaza 2.48, 2.18 and 2.55 ms (n13, n13b, n13off) | **Not met.** The crowd's own scripts average 3.40 ms over the HIGH run: the loop 0.99, figure draws 0.25, near foot IK 1.95, the IK pass 0.21 ms. The same scripts take 1.67 ms on the 5090. The on-minus-off windows read 1.96 and 2.55 ms, but they keep only 118 and 91 valid frames, so they prove nothing |
| 3 | Zero walkers in roads outside crossings | **PASS.** 0 of 31,190,942 checks. Soak (`soak.txt`, ten simulated minutes per tier): 0 of 8,200,536 in a road, a solid or off the strip | **PASS.** 0 of 7,539,852 |
| 4 | Engine-free port, goldens against the JS | **PASS.** `com.gamesystems.crowd` 0.3.10: 31 of 31 tests pass at `6e679fa`. `Runtime/Core` still has no UnityEngine reference | Same code |
| 5 | Near full rigs with foot IK; mid cheaper; far instanced | **PASS.** The coordinator accepted the mid band as baked figures and the far band as baked meshes (§3) | Same |
| 6 | CharacterCreator casts, licences in the ledger | **PASS**, unchanged | Same |
| 7 | Real-input smokes on 4 tiers | **Not met on MINIMAL.** The HIGH, MEDIUM and LOW routes complete. MINIMAL fails in all three runs: "the player did not reach the crossing within 15 s" (below) | **PASS.** All four routes complete. HIGH exits 10 on the simulation overlap below, after the route |
| 8 | Browser \| Unity sheets | **PASS.** `followup1/sbs/sbs-<tier>.jpg`, from n13 | Taken on the 5090 |
| 9 | Frame-time budget per tier (whole run, frame p50 / p95) | **PASS.** HIGH 4.17 / 6.01, MEDIUM 3.70 / 5.10, LOW 2.48 / 3.30, MINIMAL 1.56 / 2.16 ms | **Not met.** HIGH 5.96 / 27.66, MEDIUM 12.96 / 49.40, LOW 15.25 / 42.50, MINIMAL 13.45 / 35.22 ms. At the anchors, GPU p50 is 2.7–6.8 ms (inside 9 ms) and main p50 is 2.3–7.6 ms |
| 10 | No walkers through walls, props or shelters | **PASS.** The capsule audits (simulation after every tick, drawn every frame) count 0 solid overlaps. Least clearance is 0.26 m in the harness and 0.25 m in the soak | **PASS.** 0 |
| 11 | No feet sliding on near walkers | **PASS.** 4,720 contact windows, 0 over 5 cm, worst 0.53 cm | **PASS.** 5,091 windows, 0 over 5 cm, worst 0.36 cm |

The follow-up's own checks. Each one fails the smoke route.

| Check | 5090 | 3080 Ti |
|---|---|---|
| Capsule overlaps between walkers and with the player (simulation after every tick, drawn every frame) | 0 overlaps and 0 brushes under 0.5 m in all 12 runs. The drawn player gap is at least 0.60 m | Drawn: 0. Simulation, on HIGH only: one pair 0.43 m apart for 0.4 s (13 frames) |
| Near walkers round the stopped player | 0 or 1 within 1.5 m at both stops | 0 |
| Pre-IK slide p95 (limit 5 cm), HIGH / MEDIUM / LOW / MINIMAL | n13: 5.26 / 3.20 / 5.10 / 5.85. n13b: 5.43 / 3.33 / 4.44 / 6.31. n13off: 5.92 / 3.24 / 4.44 / 6.21 | 5.02 / 3.33 / 4.09 / 3.24 |
| Pelvis drop p95 (limit 5 cm), hip height | 1.75–3.0 cm. Hips at a median 105–106% of leg length; under 90% in 0.07–0.14% of frames | 1.75–2.75 cm. 105–105.5%; under 90% in 0.14–0.36% of frames |

**Crowd CPU.**

- A parallel Burst job places, phases and view-culls every mid and far figure. A Burst counting sort then groups the figures by cast and pose, with bounds per bucket, and the draws come straight from the job's arrays (`1d56bc7`). Culling is per figure, not per cell.
- Near rigs that no camera drew skip their pose and foot IK: 31.8 of 60 on HIGH.
- Result: HIGH passes on the 5090. On the 3080 Ti box the crowd's own scripts are 3.4 ms, and the near rigs' foot IK is 1.95 ms of that.
- Not done: one instanced draw per cast with a pose index (the figure draws are only 0.15–0.25 ms), and a development-player profile of the Animator and skinning sync.

**Bodies kept apart.**

- **Audits.** The capsule audits check every walker against its neighbours and the player: the simulation after every tick, and the drawn bodies every frame.
- **Steer (`com.gamesystems.crowd` 0.3.9).** `DrawnSpacing.Steer` and `Carry` give near walkers a soft steer round each other and round the player when they come within 0.4 m of the spacing (`--crowd-steer`; 0 turns it off). The steer feeds the gait follower's target: gain 16, held 0.8 s, at most 0.4 m, halved where it would aim off the walk strip. The hard push is now only for what the steer leaves.
  - In the GameSystems test, a head-on pair is pushed 0.063 m instead of 0.296 m and passes 0.51 m apart.
- **Standing walkers (0.3.10).** A standing walker takes no steer, and the walker passing it takes all of it. Before this change the steer made standing walkers shuffle: LOW's pre-IK p95 rose to 6.48 cm in build 12.
- **A/B on the 5090.** The steer is kept on: it helps a little on HIGH and makes no difference on the other tiers (pre-IK row above).
- **Soak.** Simulated walkers on MEDIUM brushed 5 times (closest 0.48 m) with 0 overlaps. The other tiers had none.

**The near gait (item 3 of the brief).**

- **Root cause.** The drawn root followed the simulation's smoothed position while the clip's stride did not match it, so planted feet slid until the IK hid it (up to 62 cm in the first record).
- **The fix.**
  - The root is now a gait follower. It moves back by its planted foot's drift and turns about that foot.
  - Walks start on the anchor foot, and the stride is speed-warped.
  - Glides are smoothed (`SmoothGlide`, 0.3.8), with a 2 s grace at crossings. A shoved walker steps aside.
- **Result.** In pure walking windows p95 is now 3.0–4.0 cm and the median 0.4 cm.
- **What is left.** The tail over 5 cm is in transition windows (HIGH, both boxes):
  - starts: p95 22–25 cm
  - stops: 19–22 cm
  - pushes: 23–26 cm
  - standing shuffles and stand turns: 10–15 cm
  - Animator blends: 7–9 cm
- **Against the target.** The target is met on MEDIUM and LOW on both boxes and on MINIMAL on the 3080 Ti. It is missed on HIGH by 0.02 cm on the 3080 Ti and by 0.3–0.4 cm on the 5090, and on MINIMAL by 0.9–1.3 cm on the 5090.
- After IK, no planted foot moves more than 0.53 cm (item 11).

**Sequences.** The new 45-frame, 30 fps sequences on four tiers (`followup1/sequences/<tier>-<downtown|plaza>-near-walker.jpg`) read as natural walking: heel strike, a planted stance, toe-off, arm swing, and neighbours walking clear of each other.

**Cast 7's trenchcoat.** The cloth proxy was fixed; the skin weights were not changed. `CrowdCloth` eases the hem toward a skirt's weights from the thighs, and the back panel follows a trailing calf (`BackStrength` 0.15). The coat sequences (`<tier>-<anchor>-coat-walker.jpg`) show no flare at full stride and no calf through the back panel.

**The two walkers by the downtown-stop signal pole.** Both are crossers on the crossing (`j:303.198:252.679`): the stop-shot census gives mode `cross`, edge `crossing`, at 1.35–1.75 m/s. The road audit counts 0 walkers outside crossings, and the build 11 HIGH stop shot shows nobody standing on the asphalt. No fault.

**The MINIMAL route on the 5090.** All three build-13 runs fail the route. A walker near (-296, 261) on the downtown approach holds the player for about 4 s, so the player reaches the crossing after the 15 s limit. Build 12 held it for 1 s and passed. With the steer off it fails the same way, so the steer is not the cause. The 3080 Ti MINIMAL run passed.

**Tests.**

- GameSystems `com.gamesystems.crowd`: 31 of 31.
- `OpenCity.Crowd.Tests`: 13 of 13 (the harness mirrors the steer, `Still` and the crossing grace).
- CityData: 8 of 8. Smoke: 8 of 8.
- PlayMode: 64 of 64 (`umxjgmprh29d3`). EditMode: 49 of 49 (`umxjgomva2ddd`).

**Not merged.** The lane stays off main until these pass:

- items 2 and 9 on the 3080 Ti box
- item 7 on MINIMAL
- the pre-IK slide on HIGH (both boxes) and MINIMAL (5090)
- the 3080 Ti HIGH simulation overlap

**Left (follow-up 2):**

- **A quiet 3080 Ti bench.** The owner off the box and the GPU held at P0/P2 through each run, then a development-player profile of the Animator and skinning sync. Foot IK is the largest crowd script there (1.95 ms on HIGH): fewer full-quality IK rigs, or half-rate IK past the nearest few.
- **The pre-IK tail in starts, stops, pushes and stand turns.** Carry the anchor foot through the Animator's transitions, and treat a push as a step.
- **The MINIMAL stall.** The walker at (-296, 261) should yield to the player, or the player's sidestep should clear it sooner.
- **The simulation overlap on HIGH (3080 Ti).** At a crossing mouth, at 38.7 s, the wanderer `pedestrian-920` and the crosser `pedestrian-1750` were 0.43 m apart for 0.4 s. GameSystems `Bodies` let the crosser into the wanderer's capsule. The drawn bodies stayed apart.
- **Carried over.** One instanced draw per cast with a pose index. No parked cars (U6). Off-screen near rigs are not drift-measured.

#### U7b follow-up 2 (2026-12-12): the frame gate, a quiet 3080 Ti bench, walkers yield, an upright gait

Evidence: [`docs/evidence/u7b/followup2/`](evidence/u7b/README.md#follow-up-2-2026-12-12). origin/main is merged into the lane at `81b7c73` (no rebase). Build 18 is the IL2CPP player from the tree of `29f0c11` (unity-run snapshot `2cad8c1179`, job `umxjn4bxh54f6`) on GameSystems `com.gamesystems.crowd` 0.3.11 (tag `com.gamesystems.crowd/v0.3.11`, kits pinned at `5d455cf`). The development player for the marker profile is build 15 (`win64dev-c424ab9d8c.zip`). Smokes ran one at a time through gpu-run at 2560x1440: the 5090 runner over the farm, the 3080 Ti box with `--local` on the private desktop.

**A quiet 3080 Ti bench.** Each local run waited until unity-run held no editor slot, the GPU was idle at P8 or P5 with no other player, Chrome, Blender or Unity process, and CPU load was under 35%. HIGH started after 26 min, MEDIUM after 35 s, LOW after 24 min. MINIMAL's first wait ran out after 40 min while another lane held an editor slot; it ran at 03:41 after 35 s. `q13` is the quiet baseline on build 13; `t13` was the loaded follow-up 1 run.

| # | Brief item | Result |
|---|---|---|
| 1 | Merge origin/main | **Done.** `81b7c73`, a merge commit |
| 2 | The frame gate | **Done.** `--frame-p95-budget MS` (player-crowd defaults to 16.6 ms on every tier): a route whose measured frames' p95 is over it is not ok and exits 11. EditMode `SmokeArgsTests` cover the parse |
| 3 | Perf on the 3080 Ti | **Frame p95 inside 16.6 ms on all four tiers, quietly** (below). Follow-up 1's "foot IK 1.95 ms" was mostly the smoke's own drift measure (`footIkMeasure`, 1.82 ms on HIGH now), which a shipped build does not run. The IK itself is 0.17 ms on HIGH: full-quality IK only for the nearest 16 / 12 / 10 / 8 near rigs (HIGH / MEDIUM / LOW / MINIMAL; was all 63 on HIGH), Minimal (one ray a foot) beyond. The development profile (below) puts the Animator's main-thread markers at 1.82 ms a frame on HIGH on the 3080 Ti (1.26 on the 5090) and skinning at 0.72 ms (0.33) |
| 4 | Pre-IK slide p95 < 5 cm on HIGH and MINIMAL | **Met.** HIGH 4.13 / 4.43 (5090 n18 / n18b) and 4.02 (3080 Ti t18); MINIMAL 4.26 / 4.23 (5090) and 1.85 (3080 Ti). **LOW is now noisy round the limit:** 6.05 / 4.62 (5090) and 6.26 (3080 Ti), so its route exits 10 in two of three runs (Left) |
| 5 | The MINIMAL stall | **Fixed.** GameSystems 0.3.11: a walker the player walks at steps aside, square to the player's approach, at any tick rate (`Bodies.YieldToPlayer`, `StepAside`), and the shove leads the approach. MINIMAL routes complete on both boxes, 0 stalls, about 49 s on the 5090. The new GameSystems test walks the player through a busy sidewalk at a low tick rate without being held |
| 6 | Gait | **Upright.** `FootIK` lifts the hips until each leg, planted or swinging, is at most 0.995 of its length to the ankle goal (at most 8 cm). The SmoothDamp target had been held at or below 0 on the flat, so the lift never applied. Stance knee median 39.5° → 27°, hips 105.5–106% → 108.5–109.5% of leg length, pelvis drop p95 still 1.5–2.75 cm. The 30 fps sequences show an upright walk on every tier: a straight stance leg at mid-stance, a modest stride on HIGH downtown |
| 7 | Simulation overlaps | **0 on both boxes in every run.** GameSystems 0.3.11 adds an untangle pass after each tick that parts any pair closer than two radii, and `Legal` re-queries after a solid push-out. Soak: 0 walker overlaps and 0 brushes on every tier |

| Measure (3080 Ti unless noted) | HIGH | MEDIUM | LOW | MINIMAL |
|---|---|---|---|---|
| Frame p95, whole run (ms): follow-up 1 `t13` (loaded box) → quiet `q13` (build 13) → quiet `t18` (build 18) | 27.66 → 13.40 → **16.54** | 49.40 → 12.15 → **13.86** | 42.50 → 11.08 → **9.33** | 35.22 → 6.50 → **6.62** |
| Frame p95 at the downtown / plaza anchors (ms), `t18` | 19.59 / 26.05 | 16.06 / 14.63 | 9.64 / 8.47 | 6.78 / 6.07 |
| Crowd cost, on minus off, downtown / plaza (ms): `q13` → `t18` | 1.64 / 1.46 → 2.26 / 2.73 | 0.66 / 0.32 → 1.52 / 0.56 | 0.80 / 0.80 → 0.05 / 0.87 | -0.25 / 0.68 → -0.01 / 0.63 |
| Crowd scripts as shipped (ms), `t18`: loop, figure draws, foot IK, IK pass, drawn spacing | 2.05 | 1.38 | 0.79 | 0.52 |
| Foot IK and drift measure (ms): follow-up 1 `t13` → `q13` → `t18` IK + measure | 1.95 → 1.78 → 0.17 + 1.82 | → 1.19 → 0.11 + 1.21 | → 0.87 → 0.07 + 0.88 | → 0.55 → 0.04 + 0.61 |
| Pre-IK slide p95 (cm), `q13` → `t18` | 4.63 → 4.02 | 3.05 → 2.91 | 4.63 → 6.26 | 3.56 → 1.85 |
| Pre-IK slide p95 (cm), 5090 `n18` / `n18b` | 4.13 / 4.43 | 2.31 / – | 6.05 / 4.62 | 4.26 / 4.23 |
| Overlaps, simulation / drawn, `t18` and all 5090 runs | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| Feet after IK: windows over 5 cm, `t18` | 0 of 2017 | 0 of 1373 | 0 of 850 | 0 of 627 |
| Route, `t18` / `n18` | exit 0 / exit 0 | exit 0 / exit 0 | exit 10 (pre-IK) / exit 10 | exit 0 / exit 0 |

The crowd cost windows on HIGH keep 309 and 78 valid frames (downtown, plaza), so the plaza figure is loose. The 5090's frame p95 is 5.72 / 4.92 / 3.50 / 2.19 ms (n18).

**The anchor.** `CrowdBody` now follows both pinned feet of a double support, weighted by each foot's contact and moved over to the foot pinned first as the idle blend rises (`FootIK.AnchorFeet`, `--crowd-anchor-blend`, on by default). A pin keeps its pushes until its foot lifts. On the 5090, HIGH with the blend off is 5.17 cm (`n18off`).

**Development profile** (build 15 development player, HIGH, downtown, crowd on minus off, ms a frame summed over threads). 3080 Ti (`runs/d15t-high.results.json`): the main-thread Animator markers (`Animators.Update` 0.86, `DirectorUpdateAnimationEnd` 0.66, `DirectorUpdateAnimationBegin` 0.30) 1.82, `Animator.ProcessGraph` 0.87, `Director.PrepareFrameJob` 0.80, `EvaluateRetargeter` 0.34, `EvaluateIK` 0.27, `EvaluateTwistBone` 0.23; skinning (`MeshSkinning.*`) 0.72; the crowd cost in that player 3.22 / 3.10 ms. 5090 (`runs/d15-high.results.json`): `Animator.ProcessGraph` 2.23, `Director.PrepareFrameJob` 1.30, `EvaluateClip` 1.11, `Animators.Update` 0.58, `AnimatorControllerPlayable.PrepareFrame` 0.52, `EvaluateIK` 0.43, `DirectorUpdateAnimationEnd` 0.41, `EvaluateRetargeter` 0.30, `DirectorUpdateAnimationBegin` 0.27, `EvaluateTwistBone` 0.22; skinning (`MeshSkinning.*`) about 0.33. The Animator's humanoid IK pass, retargeter and twist bones are about 1 ms of it.

**Tests.** GameSystems `com.gamesystems.crowd` 32 of 32 at `5d455cf`. `OpenCity.Crowd.Tests` 13 of 13 (Release). EditMode 53 of 53 (`umxjkdnh08194`). PlayMode 64 of 64 at `a40db7a` (`umxjl7okd666c`).

**Not merged.** Left:

- **LOW pre-IK slide.** The tail in starts (p95 19–24 cm), stops, standing turns and pushes (21–29 cm) sets LOW's p95 at 4.6–6.3 cm run to run; plain walking windows are 1.5–1.7 cm. The blend raised `snapped` windows on LOW (p95 2.4 → 6–10 cm). Next: treat a push as a step, and carry the anchor through the Animator's start and stop transitions.
- **HIGH on the 3080 Ti** passes the whole-run gate by 0.06 ms; the plaza anchor's frame p95 is 26 ms. The near rigs' Animator (1.82 ms of main-thread markers on the 3080 Ti) is the next cost: fewer near rigs at the plaza, or a lower Animator rate past the nearest few.
- **Carried over.** One instanced draw per cast with a pose index. No parked cars (U6). Off-screen near rigs are not drift-measured.

#### U7b follow-up 3 (2026-12-12): LOW slide under 5 cm, a per-view frame gate, fewer near rigs on HIGH

Evidence: [`docs/evidence/u7b/followup3/`](evidence/u7b/README.md#follow-up-3-2026-12-12).

- **Players.** The final player is build 4, IL2CPP, from the tree of `ece8b19` (`win64-ece8b194c5.zip`, unity-run job `umxk7jxr01d39`). Builds 1 (`3eb7f65`) and 3 (`692ff3a`) carry the A/B and the repeat LOW runs.
- **GameSystems.** `com.gamesystems.crowd` 0.3.12 (`aa19f73`): `Gait.PullX/PullZ`, the pull toward the simulation as a vector. Then 0.3.13 (`c456763`, tag `com.gamesystems.crowd/v0.3.13`): `DrawnSpacing.PushCarry`.
- **Kits.** Pinned at `a2d879e` (branch `lane/u7b-crowd-f3-kit`). It is crowd 0.3.13 on the GameSystems commit OCU main uses, so vehicles stay at 0.2.0.
- **How the smokes ran.** One at a time through gpu-run.
- **The 3080 Ti was not quiet.** Its runs passed the quiet check (GPU idle by utilisation, no Unity, OpenCity, Chrome or Blender process, CPU under 35%). But MTGA and a bot launcher for it ran through every build-4 run, and the GPU showed 11–24% use at P8 between runs.

| # | Brief item | Result |
|---|---|---|
| 1 | LOW pre-IK slide under 5 cm p95, 3 of 3 runs; no regression on HIGH or MINIMAL | **Met.** LOW p95, 5090: 1.79 / 1.50 / 2.52 cm (build 3), 1.50 (build 4), 2.55 without the event films. LOW p95, 3080 Ti: 1.37. Was 4.5–6.3. HIGH 2.46 (5090) and 2.60 / 1.88 (3080 Ti), was 4.0–4.4. MEDIUM 0.98 / 1.11. MINIMAL 1.15 / 1.51, was 1.85–4.26. Feet after IK: 0 windows over 5 cm. The changes are listed below the table |
| 2 | The frame gate over the whole route and every crowd view | **Done.** `FrameGate` puts every measured frame of player-crowd into its view: fill, anchor, crowd-off, look, walk, crossing, stop, events, end. Shots, films and the plaza teleport are counted apart. The route and every view with 20 or more frames must be at p95 ≤ 16.6 ms, or the route exits 11. `results.player.frameGate` has each view's frame, main work, present wait, render thread and GPU. EditMode `FrameGateTests` cover it. **5090: every view passes on all four tiers** (route p95 6.56 / 6.52 / 4.83 / 2.74 ms) |
| 3 | 3080 Ti HIGH crowd views at 16.6 ms or less | **Partly.** The anchors went from 19.59 / 26.05 ms (`t18`) to 15.46 / 16.05 (`t4b`) and 17.46 / 15.77 (`t4`). The plaza look, walk, stop and events views are still 21–28 ms p95, and the box was not quiet (see above). MEDIUM, LOW and MINIMAL on the 3080 Ti also fail some views (16.5–27.7 ms) while their main-thread work is 5–15 ms. Detail below the table |

**Item 1, the LOW changes.**

- **Same-frame anchor.** `FootIK.AnchorNow` puts the body back on the pins inside the IK pass.
- **Pulls on the pins.** A pull toward the simulation stays on the pins as a push (`--crowd-pull-pins`; the 0.3.12 vector).
- **Snapped poses.** A new person, or a walker entering the near band, starts its Animator in the root's state (`--crowd-snap-pose`).
- **Push carry.** A hard push is carried into the steer offset, so the walker walks it instead of being pushed again (0.3.13, `--crowd-push-carry`).

On build 1 with the first three off (`f3aoff-low`), LOW was 4.33 cm, with the slide in starts (141 cm summed), walking turns (114) and stands (94).

**Item 3, the levers.** HIGH now draws 40 near rigs instead of the tier's 60; the other 20 go to the mid band (`--crowd-near=60` restores them). HIGH and MEDIUM near rigs off screen now cull their Animator completely (`--crowd-cull-complete=off` restores the old mode). On the 5090, the HIGH crowd cost (downtown / plaza) went from 2.34 / 2.61 ms to 1.92 / 2.44 ms.

**Item 3, why the plaza views still fail.**

- **The smoke's own measure.** The near rigs' drift measure accounts for most of the main thread in those views. On HIGH, main-work p95 is 17–26 ms with it and 7.4–9.5 ms without (`t4nm-high`). A shipped build does not run it.
- **The rest is not main-thread work.** With the measure off, frame p95 is still 20–25 ms in three plaza views. Up to half of those frames have invalid timings (the present wait is the whole frame).
- **A later attempt.** Reading each leg's stretch once a frame did not lower the measure's average (1.97 ms against 1.82).

**Event films.** On downtown, the route waits up to 8 s for a near walker within 9 m that is about to start, stop or turn, and films it for 60 frames at 30 fps. Build 4's camera stays in one place and turns with the walker. The JSON records whether the event came. In five LOW runs, downtown filmed a start in all five (the start came in all five films). It filmed a turning walker in all five, which turned 20–176° in the 60 frames. It filmed a stop in two of the five (both came). The plaza found no candidates.

**Tests.**

- EditMode: 66 of 66 at `ece8b19` (`umxkbcjs80c62`). PlayMode: 64 of 64 at `ece8b19` (`umxkc8bssd090`).
- GameSystems crowd 0.3.13: 33 of 34. `BodiesKeepWalkersApart`'s "mean crowd tick < 3 ms" fails at 3.0–3.2 ms on the loaded box, as a timing flake.

**Not merged.** Left:

- **3080 Ti.** HIGH's plaza walk views, and the views over 16.6 ms on the other tiers. They need a quiet box to tell contention from cost, and a cheaper drift measure (or one gated apart) for the walk views.
- **Walkers sensing the vehicle layer.** Not landed here; it is only on `origin/lane/u5-followup` `df44b85`.
- **The GameSystems timing test.** It flakes under load (above).
- **The plaza event films.** They found no candidates.
- **Carried over.** One instanced draw per cast with a pose index. No parked cars (U6). Off-screen near rigs are not drift-measured.

---

### 6.7 U8 acceptance record: mission and HUD, Corner Courier end to end (2026-12-12)

Evidence: [`docs/evidence/u8/`](evidence/u8/README.md). Player: IL2CPP release build from `lane/u8` at `b116dc3` (origin/main `e60ded3` merged in); GameSystems `com.gamesystems.missions/v0.1.0` (pinned in `kits.lock.json`).

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | Corner Courier completes end to end with real input, exit 0 | **PASS on 4 tiers** | `mission-city` on HIGH, MEDIUM, LOW and MINIMAL (jobs `jmxk0h7mk4cb8`, `jmxk0lbfx9610`, `jmxk0nyl9fc72`, `jmxk0xkhs525b`, RTX 5090): passed, payout $115, 85.6 s of 160 s, exit 0 |
| 2 | No two UI Toolkit rects intersect at 1080p and 1440p (PlayMode) | **PASS** | `HudLayoutTests` 6 of 6, also at 720p, 2560x1080 and 4K; the smoke's staged all-HUD state has 9 elements and 0 overlaps on every tier |
| 3 | Shots against the browser | **PASS** | `sheets/compare-<tier>.jpg`, browser job `jmxk0led556c5` |
| 4 | EditMode and compile | **PASS** | 68 of 68 |
| 5 | Drive leg with the real U5 car | **Done later, in U5e** | `CarVehicleLeg` replaced `NoVehicleLeg`; the `mission-drive` smoke enters, drives and leaves the car with real input (§6.11) |

**U8 fix (build `b307afb094`, lane/u8-fix)**

The Unity shots under `unity/` and the sheets are the fix reshoot; the browser shots are the earlier ones (job `jmxk0led556c5`), reused.

- Banner: the start prompt "J · Start mission · Corner Courier" now draws on one line inside its box (the box grows to a max width of 608; longer text wraps inside it). `HudView.TextOverflows()` checks measured text against its box.
- District: the label comes from the city export (`districts.json`, nearest-bbox rule, 450 ms debounce like the browser). All 4 smokes read "Ledger Heights".
- Start ring vs streetlight: no mismatch. Nearest lamp is 4.31 m from the ring centre, ring radius 1.15 m, ring uses the browser's own coordinates. The smoke now steps to the ring centre (310.2/272.2 vs the browser's 310.2/272.7).
- Smokes (jobs HIGH `jmxkrkrd041df`, MEDIUM `jmxkrniedd1f0`, LOW `jmxkrqfb9879b`, MINIMAL `jmxkrt8oh1099`): all passed, $115, 86.1 s from start, HUD elements 9, overlaps [], textOverflows [].

| Tier | Frame p50 / p95 | GPU p50 |
|---|---|---|
| HIGH | 1.62 / 2.21 ms | 0.75 ms |
| MEDIUM | 1.53 / 2.04 ms | 0.51 ms |
| LOW | 1.27 / 1.66 ms | 0.36 ms |
| MINIMAL | 1.00 / 1.20 ms | 0.20 ms |

Tests: PlayMode `HudLayoutTests` 12 of 12 (job `u8fixplay14`), EditMode pass (`u8fixedit3`).

- Also: `docs/MISSIONS.md` written (VehicleLeg reference), `tools/minimap-base.mjs` regenerates `minimap-base.png.bytes` byte-identical, `tools/mission-districts.mjs` generates `districts.json`.

**U8 follow-up (build `6da1b15509`, lane/u8-follow, 2026-12-13)**

Evidence: [`docs/evidence/u8/README.md`](evidence/u8/README.md#u8-follow-up-build-6da1b15509-laneu8-follow-2026-12-13). Unity shots and sheets are this reshoot; browser HIGH reshot (job `jmxkyw59468cd`), other browser tiers from `jmxk0led556c5`.

| # | Item | Status | Evidence |
|---|---|---|---|
| 1 | Smoke camera yaw π at hud-02/03/04; hud-06 at the browser's spot | **PASS on 4 tiers** | hud-02/03/04 at 310.25/272.75 yaw 3.141 (browser 310.25/272.68, π); hud-06 at 366.67/122.41 yaw 1.595 (browser 366.60/122.19), 0.23 m off; hud-05 0.01 m, hud-07 0.65 m off |
| 1b | hud-08 at the browser's spot | **PARTIAL** | 455.58/21.57 vs 455.48/20.00, 1.57 m short (the walk to the drop has a 3.5 s timeout); framing still matches |
| 2 | Root cause of the "Courier" wrap, with a test that fails on the old code | **PASS** | TextCore queues kerning for new glyphs until the next generation, so the first measure is 291.81 px and the mesh 292.017 px in a 292 px box. Fix: HudView owns its FontAsset and prewarms with `TryAddCharacters(..., includeFontFeatures: true)`. `HudTextMeasureTests` fails on `928f024` (`u8fmut928`, 2 lines at 5 sizes) and on main's U8 fix (`u8fmutmain`), passes here (`u8fmeasure4`, `u8fplay1`) |
| 3 | District tool with the OpenCity pin | **PASS** | `tools/mission-districts.mjs` falls back from pin `6a3255b9` to a sibling working tree or `origin/master` (names since `7edc1aa5`), or takes `--opencity`, `--ref` or `--fetch`; `tools/tests/mission-districts.test.mjs` |
| 4 | Corner Courier end to end, 4 tiers | **PASS** | jobs HIGH `jmxl44yyt1c97`, MEDIUM `jmxl4nshzcfa1`, LOW `jmxl4bjflf9fc`, MINIMAL `jmxl4fqxn3b23` (RTX 5090): $115, 85.5–85.6 s, 9 HUD elements, 0 overlaps, 0 text overflows, "Ledger Heights", exit 0 |
| 5 | Tests | **PASS** | EditMode 78 of 78 (`u8fedit1`), PlayMode 81 of 81 (`u8fplay1`), node 38 of 38 |

| Tier | Frame p50 / p95 | GPU p50 |
|---|---|---|
| HIGH | 1.57 / 2.14 ms | 0.72 ms |
| MEDIUM | 1.56 / 2.34 ms | 0.49 ms |
| LOW | 1.74 / 3.16 ms | 0.34 ms |
| MINIMAL | 1.00 / 1.37 ms | 0.24 ms |

Open:
- hud-08 is 1.57 m short of the drop.
- The idea that the Ledger Heights label's pre-warm hid the wrap in an earlier mutation run is not tested.
- The old browser MINIMAL hud-08 shot has no banner (capture timing); reshoot it with the next browser run.

### 6.9 U6 acceptance record: traffic in Unity (2026-12-12)

Branch `lane/u6`. GameSystems `com.gamesystems.traffic/v0.2.0` (`TrafficRun`, `SignalFaces`; GS main `2cacd4b`), unchanged in the follow-up; follow-up 2 (protected left, below) pins `com.gamesystems.traffic/v0.2.1` (`631d472`, GS branch `lane/u6-traffic-021`). Evidence in `docs/evidence/u6/` (README there). Two builds, both IL2CPP release, on the RTX 5090 farm runner at 2560x1440:
- `93a56f2`: the headless sim and soak runs (`traffic-sim`), the 35-car and night city shots. The sim code is unchanged since.
- `80d166b` (follow-up after the first verify failed): the city shots on 4 tiers and the player drive on 4 tiers.

| # | Check | Result | Numbers |
|---|---|---|---|
| 1 | Junction entries and conflicts per seed within 2% of JS | **PASS** | 12 tier x seed runs (240 s), identical to JS: HIGH 154/8, 146/3, 145/5 (entries/conflicts); MEDIUM 122/6, 117/5, 112/4; LOW 52/0, 56/0, 49/2; MINIMAL 2/0, 0/0, 0/0. Red-light runs 0/0, stuck 0/0, recoveries equal |
| 2 | 10-minute soak with 35 near cars | **NOT MET as written** | seed 1704, 600 s: 35 cars in total, of them at most 15 in the near band. Entries 438/438, conflicts 29/29, red-light runs 0 (JS 0), stuck cars 0, longest standstill 49 s (JS 49 s). The tier budget (35 cars on HIGH at density 1.35) and the near band radius set the near count; 35 near cars was not run |
| 3 | CPU <= 1.5 ms | **PASS** | traffic tick mean/max ms (`93a56f2`): HIGH 0.039/0.715, MEDIUM 0.041/0.635, LOW 0.027/0.328, MINIMAL 0.011/0.138, HIGH 35 cars 0.045/0.871. Rendered city (`80d166b`), traffic CPU max ms: HIGH 0.60, MEDIUM 0.42, LOW 0.90, MINIMAL 2.23 (one frame; mean 0.023) |
| 4 | Tier shots show the far band | **PASS** | `80d166b` junction camera, cars drawn (far) at the first shot: HIGH 17 (12), MEDIUM 11 (7), LOW 6 (3), MINIMAL 4 (2). Signals between the two shots: HIGH x=Red z=Left -> x=Red z=Red, MEDIUM x=Red z=Green -> x=Green z=Red, LOW x=Green z=Red -> x=Red z=Green, MINIMAL x=Red z=Red -> x=Left z=Red |
| 5 | Player drive through the junction, real keyboard input (`traffic-drive`) | **PASS** | All 4 tiers, Mote, junction `j:152.24:252.679`, lane group x. Waited at the red: HIGH 16.8 s, MEDIUM 21.1 s, LOW 9.6 s, MINIMAL 2.5 s; entered on red: no on any tier. Cars queued behind at the red: 4, 4, 3, 2. Closest traffic car to the player car's body (oriented footprints): 1.40, 1.40, 1.40, 1.75 m (check >= 0.5 m); centre to centre 3.35 m at the least. Impacts 0 on every tier. Hold after the exit, until a car stops behind: queued 2, 3, 2, 1, the nearest 6.02 m behind (centres) |

How the follow-up fixed the failed verify:
- **LOW white blob by day.** The cause was a NaN, not car glass. The decimated far car meshes had triangles drawn with zero vertex normals: Mote far had 18 of them, 0.095 m² in all. URP normalises the normal per pixel, and normalize(0) is a NaN. The bloom prefilter's clamp turned that NaN into 65472, which spread over half the screen, while the NaN pixel itself tonemapped to the black centre. MEDIUM and HIGH did not show it because STP drops NaN pixels. MINIMAL did not show it because it had no cars.
- **Blob fix at the source.** `tools/traffic/occar.py` repairs the OCCAR1 files: it drops the triangles without area, rebuilds zero normals from the face normals, and normalises short normals. `export_cars.py` runs it, `TrafficMeshes` repairs at load too, and a dotnet test checks every car mesh. Far triangles are now 1004, 948 and 1004, down from 1100.
- **Blob safety net.** Stop NaN is on for the LOW and MINIMAL cameras (`TierVolume`), and LOW's bloom clamp is 256. The glass smoothness cap from the first attempt is reverted. No LOW, MINIMAL or other-tier shot of `80d166b` has a blob: pure-white pixels are 0.000-0.018 % of each frame.
- **MINIMAL junction without cars.** The live runner called a 60 m disc round the camera "visible", and MINIMAL's outer band is 56 m, so after the first spawns it never spawned again. It now uses the browser's camera rule (`life.js` createVisibility): within 8 m, or inside the horizontal FOV + 0.23 rad. MINIMAL now shows 5 cars, 4 of them drawn.
- **Signal group.** The drive route reads the signal group from the connector edge (`connector.Group`), as the sim does, not from the lane.
- **Red-light wait.** The drive stages 30 m before the line until the lane's green ends, so it reaches the line on red and waits. A car-following rule keeps it 8 m (centres) behind traffic ahead. Rear-facing shots from ahead of the car show the queue at the red (`drive-<tier>-line-rear`) and in the hold (`drive-<tier>-hold`).
- **Vehicle layer.** The traffic proxy colliders are on layer 8 "Vehicle", the player car's layer from main; there is no separate proxy layer. The player's wheel and impact rays skip that layer. The first verify counted 6 impacts on HIGH and 16 on MEDIUM, most likely those rays hitting the proxies on their old layer; now there are 0.
- **Shader include.** `OCCar` moved to its own include, `OpenCityCar.hlsl`, as the crowd's did. `OpenCityLook.hlsl` is main's again, so a car change no longer recompiles all 106 look shaders.

Honest notes:
- "Stuck 0" is the stuck-monitor count. The sim does run gridlock recoveries (HIGH seed 20261210: 3; soak: 3), the same count as JS.
- The observer is the signalled junction nearest the spawn. The spawn itself gave degenerate MINIMAL runs.
- The soak is the headless `TrafficRun` on the player build, not 10 minutes of rendered frames.
- The far meshes drop some lamp parts.
- MINIMAL's red wait is short (2.5 s): the side street's green there is at its minimum.
- The 35-car and night city shots are from `93a56f2`, before the mesh repair. Both are HIGH, where STP had hidden the NaN.

Open:
- Check 2 as written (35 near cars).
- No keyboard-driven free traffic camera; the city route uses a fixed harness camera.

**Follow-up 2: protected left (2026-12-12, build `9360a50`, evidence [`docs/evidence/u6/leftfix/`](evidence/u6/README.md#follow-up-2-protected-left-build-9360a50)).** The verify found one must-fix: a protected left lit the whole axis, so the held approach saw a full green. `SignalFaces.For(phase, axis)` returned Left for either direction on the axis, `CarCatalog.PackLamp` mapped Left to the green lamp, and `SignalHeads` lit faces per axis. The browser (life-view.js drawSignals) shows the left colour `#c6e949` only on the pole whose direction matches `${axis}:${dx+dz}`, red on every other pole.

The fix:
- **Per approach.** GameSystems `com.gamesystems.traffic` 0.2.1 adds `SignalFaces.For(phase, axis, sign)`. A left group `axis:s` (TrafficGraph names it by the entry lane's direction of travel) lights only the approach travelling `s`. The opposite approach stays red, also through the left's clearance. `SignalHeads` groups its faces by approach (axis and `-Facing`, `SignalHeadLayout.Approach`).
- **Arrow lamp.** The board gets a fourth section with a left arrow (part 9, user-value bit 3), in the browser's left colour (linear `#c6e949`). Left no longer packs to the green bit.
- **Tests.** dotnet `ProtectedLeftLightsOnlyTheFacesTheTurningLaneSees` covers all 128 left groups of the export: the group sign equals the entry lane's direction, 4 arrow faces per left look back against it, and every other face is red. EditMode `SignalHeadsTests` builds the real faces and checks that each of the 4 lefts lights only its approach, with the arrow face's transform looking against the turning cars; it also checks the clearance and the through stage. EditMode 78/78 (unity-run `u6leftedit1`); GS traffic tests 34/34; OCU traffic dotnet 19/19.
- **traffic-city** runs on to the junction's protected left and shoots it from the turning approach (`left-turning`) and the held one (`left-held`). It exits 7 if the turning approach is not on the arrow (or its amber) or the held approach is not red.
- **MINIMAL red wait.** `traffic-drive` now stages at the line (`--stage 6`, was 30 m back), so the car waits through the whole red. `drive.redLengthS` is the red the controller gave the group. The browser reference is `tools/traffic/red-reference.mjs` -> `docs/evidence/u6/js-red-reference.json`: the JS signal at this junction, without a player car, over 3 seeds x 240 s. JS reds of group x: HIGH 19.0-40.8 s, MEDIUM 24.0-39.7 s, LOW 20.1-36.1 s. On MINIMAL the JS signal rests on x: one red of 8.6 s in the three runs, because the cross street rarely calls.

| Check | Result | Numbers (IL2CPP `9360a50`, RTX 5090 farm runner, 2560x1440, gpu-run jobs `jmxkxpaq8f377` ... `jmxky18cjb53d`) |
|---|---|---|
| Protected left lights only the turning approach (city shots, 4 tiers + HIGH night) | **PASS** | Left stage reached after 0.5 / 11.25 / 6.25 / 0 s (HIGH / MEDIUM / LOW / MINIMAL), groups x:-1, x:1, z:-1, x:1; night x:-1. In every left shot the lamps were exactly the turning approach = Left and the other three = Red (e.g. HIGH `x+=Red x-=Left z+=Red z-=Red`). The shots show the arrow on the 4 faces of the turning approach and red on the held approach. No exit 7 |
| Junction shot lamps | **PASS** | First shot: HIGH `z-=Left`, others red (the arrow faces the camera's approach); MEDIUM z green; LOW x green; MINIMAL all red. Cars drawn (far): 18 (13), 11 (6), 5 (3), 4 (1); night 17 (12) |
| Player drive waits the red (real keyboard input) | **PASS** | Waited at the red / red the controller gave: HIGH 32.3 / 32.5 s, MEDIUM 29.3 / 29.5 s, LOW 20.0 / 20.2 s, MINIMAL 20.0 / 20.1 s (was 2.5 s). Entered on red: no on every tier. Queued behind at the red: 4, 4, 2, 2. Closest box gap 1.40, 1.40, 1.40, 1.75 m. Impacts 0 |
| MINIMAL red vs the browser | **PARTIAL** | Unity MINIMAL now waits the whole red (20.1 s), which is inside the JS red range of the other tiers (19-41 s). The JS MINIMAL run gives one red of 8.6 s in 720 s, so there is no like-for-like MINIMAL sample. The red length is set by the cross street's calls, and the drive's MINIMAL has the player-observer's cars on it |
| Blob check | **PASS** | Pure-white pixels at most 0.004 % in any of the 58 shots |

Note on the browser: on its real-scale poles (real-props.js realSignalPoles) `dx = -sx`, `dz = -sz`, so `dx + dz` is -2, 0 or 2 and never matches a left group `x:±1`. The browser's real city therefore shows every pole red during a protected left; only its legacy grid poles (one per direction) light the left colour. Unity follows the rule's intent, which is the arrow on the turning approach and red on the held one.

Still open: check 2 as written (the 35-near-car soak) and a keyboard-driven free traffic camera. GS `lane/u6-traffic-021` (`631d472`, tag `com.gamesystems.traffic/v0.2.1`) was branched from `e8c4b1e`, not from the GS commit OCU main pins. On 2026-12-13 it was merged into GS main (`85dff71`, a one-row conflict in `unity/README.md`), and OCU main pins `85dff71` for every kit: traffic 0.2.1 with main's vehicles 0.5.5 and crowd 0.3.13 (the lane's own lock had vehicles 0.4.1).

### 6.10 Merge record: U6, U5 polish 2 and the U8 follow-up on main (2026-12-13)

Evidence: [`docs/evidence/merge-1213/`](evidence/merge-1213/README.md). The player is IL2CPP from `12abf2f`, kits at GameSystems main `691f28d`. All player runs on the RTX 3080 Ti, which other programs shared.

| Check | Result |
|---|---|
| node tools tests | 38 of 38 |
| dotnet Traffic / CityData / Smoke | 19 of 19 / 8 of 8 / 8 of 8 |
| dotnet Crowd, `-c Release` (the documented way) | 13 of 13 (`m1213fdncrowdrel`) |
| dotnet Crowd, Debug, beside the IL2CPP build | 12 of 13: the HIGH soak's crowd CPU was 5.70 ms against its 3 ms wall-clock limit (`m1213fdncrowd`). The crowd kit is byte-identical to main's |
| EditMode (`m1213fedit`) | 80 of 80 |
| PlayMode (`m1213fplay`) | 81 of 81 |
| IL2CPP `Ci.BuildWindows` (`m1213fbuild`) | exit 0, `win64-12abf2f271.zip`, 192.2 MB |

| Smoke | Exit | Frame p95 ms | Result | Job |
|---|---|---|---|---|
| car-drive Mote HIGH | 0 | 9.59 | lap 71.98 s, deepest dent 63.6 cm | `jmxlpotdl44bb` |
| mission-city HIGH | 0 | 11.79 | Corner Courier passed, $115, 85.8 s of 160 s, HUD overlaps 0 | `jmxlosekqfb9a` |
| traffic-drive HIGH | 0 | 7.22 | waited 31.5 s of a 32.325 s red, entered on red: false, impacts 0, closest box gap 1.397 m | `jmxlpoyfh5fdf` |
| traffic-drive MINIMAL | 0 | 7.88 | waited 12.683 s of a 12.864 s red, entered on red: false, impacts 0, closest box gap 1.751 m | `jmxlpwuec4428` |
| traffic-city HIGH | 0 | 7.28 | left stage `x+=Red x-=Left z+=Red z-=Red (phase x:-1 green)`; 18 cars drawn (13 far); traffic CPU mean 0.168 ms | `jmxliy8qn9d9a` |

The two `waited` figures come from the old counter, which loses time in slow frames; 6.12 has it fixed.

**Left arrow.** `hue * 4.0` came out of the tone mapping as cream. The emission is now a fixed lime; the arrow's median colour in the `traffic-city` shot is (198, 218, 93) against `#c6e949` (198, 233, 73).

**Crowd gate: an open perf item that main already had.** `player-crowd` HIGH, 8 interleaved runs per build. All of them fail the 16.6 ms per-view gate, on main's player too, and the ranges overlap. The gate stays as it is.

| ms, median (range) of 8 runs | main `3c2dc0b` | new `12abf2f` |
|---|---|---|
| plaza-stop p95 | 20.32 (14.39-35.56) | 18.43 (14.02-38.87) |
| plaza-stop mainWork p50 | 8.82 (7.36-10.53) | 8.34 (6.65-11.18) |
| plaza-stop mainWork p95 | 15.18 (12.19-20.29) | 15.67 (11.47-20.92) |
| plaza-stop gpu p95 | 4.95 (4.43-8.14) | 4.54 (4.15-8.44) |
| whole route p95 (the gate's own) | 16.18 (14.92-45.70) | 18.11 (12.98-34.28) |
| last 1200 frames: frame p95 | 15.33 (13.23-29.37) | 16.30 (12.58-25.77) |
| last 1200 frames: main p95 | 9.61 (7.84-10.35) | 9.00 (6.88-10.49) |
| last 1200 frames: gpu p50 | 2.62 (2.53-2.66) | 2.61 (2.58-2.67) |

*Corrected 2026-12-13 (6.12):* the last three rows were called "route"; they are the harness's 1200 measured frames at the end of the run. The gate's own route p95 (about 5,800 frames) is now the row above them. Its medians, 16.18 and 18.11 ms, do not differ significantly (exact Mann-Whitney, 8 against 8, p = 0.57).

**Quit crash: not reproduced.** Vireo LOW, main 4 of 6 and new 4 of 5 exit 0; 2 of main's runs timed out while two Unity builds held the CPU, and the new build's B5 (`jmxlqomk98d25`, added 2026-12-13) timed out too; all three still shut down cleanly; access violations: 0 and 0. The two arms did not run the same workload: `--prop-replay` came with U5 polish 2, main's build ignores it, so only the new build took the street-prop hit before the wall. Together with the 6 + 6 runs before the merge (6.6.3) there is no sign that the new build is worse.

**Open:**
- **HIGH crowd route on the 3080 Ti is over its 16.6 ms gate**, on main's player as on this one (all 17 A/B runs of 2026-12-13 exit 11; main's player passed once earlier that morning at 15.30 ms; the gate is unchanged). It needs a run on a quiet PC and probably more headroom in the crowd.
- **Player quit crash** (`0xC0000005` in `D3D12Core` / `nvwgf2umx` after `[smoke] pass`): 2 of 12 in the U5 polish 2 verify, not seen since on either build. Cause unknown.
- ~~Halden traffic car, near mesh: holes where the rear door skin and part of the tailgate should be.~~ Closed by 6.12; the old exporter's input files were already broken.
- `hud-08` stops 1.58 m short of the drop (U8, reported by the lane).
- No run of this build on an RTX 5090, and no MEDIUM or LOW traffic or mission smoke of the merged tree; the lanes covered those tiers.

### 6.11 U5e acceptance record: getting in and out of the cars (2026-12-14)

Branch `lane/u5e-entry`, player IL2CPP from `9278089` (build `umxn2qut27c38`, `win64-9278089f0c.zip`, 193.5 MB). All player runs on the shared RTX 3080 Ti at 1920x1080. Pictures and every number: [`docs/evidence/u5e/`](evidence/u5e/README.md).

This is the second version. An independent check of the first one (`56becd9`) found three faults its own record had missed: a hand up to 5.7 cm in the car when the player came from ahead of the door (the walk ended up to 90 degrees turned from the car), the Vireo's door glass 3.8 cm through the chest on every entry, and fingers 2 to 9 cm off the outside door handle while the record said 0.11 cm (the wrist's error against the lane's own target, not the hand's against the handle). All three are fixed at the cause below, and tests now look for each.

| Check | Result | Numbers |
|---|---|---|
| F gets in and out of all three cars, real key presses, four tiers | **PASS** | `car-entry`, 27 passes per tier (driver's door, passenger's door, six other starts, free-running with a drive): exit 0 on HIGH, MEDIUM, LOW, MINIMAL |
| Doors: driver's first, then the passenger's, else stay seated | **PASS** | Driver's door blocked: in and out at the passenger's. Both blocked: stays seated, "Both exits are blocked." Moving car: "Stop the vehicle to exit." |
| Body into the car at most 2 cm, every frame of the walk and the takes, logged | **PASS** | Worst of 77,409 frames: 1.68 cm getting out, 1.48 cm getting in, 0.59 cm on the walk. On the real skin, 24 starts: 1.3 cm. Without the car's interior parts, see Open |
| Faces the car when the take starts, from every start | **PASS** | At most 1.8 degrees and 2.5 cm off (the first version: up to 90 degrees) |
| Foot slide on the walk to the door at most 5 cm | **PASS** | 0.01 cm, in the stances the foot lock marks as planted |
| Fingers on the handle and the lever at most 1 cm | **PASS** | Skin of the four fingertips, mean in the worst frame: outside handle 0.26 cm, inside lever 0.38 cm. Wrist on handles, wheel and door at most 0.14 cm from the take's grip. Hips 2.2 cm off the seat point (limit 3 cm) |
| Camera hand-over without a jump | **PASS** | At most 15.4 m/s and 141 deg/s (limits 25 and 400), from ahead of the car round it; walking takes over within 0.4 cm |
| Beside the browser, four tiers | **PASS** | 12 side-by-side strips, 48 sheets of 45 frames, 4 chase-camera sheets, a sheet of the hands, a sheet of the starts from ahead |
| Corner Courier's drive leg | **PASS** | `mission-drive` HIGH and MINIMAL: J, walk, F, 384 m, F; paid $115, 0 impacts, done 52 s after the start |
| Drive, crash, player, mission and traffic smokes | **PASS** | `car-drive` Mote HIGH (lap 72.0 s, dent 63.9 cm), Halden HIGH (73.9 s, 28.2 cm), Vireo LOW (73.1 s, 18.0 cm); `player-city`, `mission-city` and `traffic-drive` HIGH: all exit 0 |
| `player-crowd` HIGH | **FAIL, as on main** | Only its 16.6 ms frame gate (6.10). Two pairs against main's player `180c1ae`, which fails it too, below |
| Suites | **PASS** | EditMode 156 of 156 (`umxn3z6zrb10b`), PlayMode 153 of 153 (`umxn499dwb3f5`), node 63 of 63 |

Jobs, HIGH / MEDIUM / LOW / MINIMAL: `car-entry` `jmxn2t0b4a12d`, `jmxn2z6f05ed7`, `jmxn35shmfaa5`, `jmxn3b5jf3630`; `mission-drive` `jmxn3g0oi80ff` (HIGH), `jmxn3i0ggef80` (MINIMAL); `car-drive` `jmxn3jw4pf12f`, `jmxn3m2k9f85a`, `jmxn3o7507935`; `mission-city` `jmxn3tjaef02b`; `traffic-drive` `jmxn3qbfo1650`; `player-city` `jmxn3spge6a67`; `player-crowd` new `jmxn3w82m1c85`, `jmxn46n4g19a0`, main `jmxn41k6m03c5`, `jmxn441zs3538`.

**Our own animation, no Animation Rigging.** `VehiclePose` plays the browser's takes bone by bone and `LimbIK` puts the hands where they belong; `com.unity.animation.rigging` is out of the project. It was not built a second time with the package to compare.

**The walk ends at the car.** The last steps are short (`PlayerIntent.Stride`, read by `PlayerMotor`), then he turns to the car on the spot with the feet stepping (29 degrees in 0.37 s), and only then the take starts. From ahead of the car the camera goes round it instead of through it.

**The takes are the browser's, corrected offline.** In the browser's takes the body goes through doors and roof (the Halden's arm hangs through the rear door, see `compare-high-halden.jpg`), an arm sometimes jumps 25 to 50 cm in one frame, and the fingers close beside the handle. `tools/character/vehicle-clearance` moves the body out of the metal and the glass, puts the fingers on the handles and levers, limits how fast an arm may move and keeps the posture where no hand is held. `skin.py` checks the result on the real skin.

**What the tests look for.** `CarEntrySkinTests` plays entry and exit from four starts at each door of each car and bakes the player's skin (the first version's takes fail 21 of its 24 runs). `CarEntryClearanceTests` checks the takes at four moments per frame, the hands leaving the wheel and the posture after the door is pushed shut. `CarEntryRunTests` plays twelve whole entries and exits with the smoke's limits (worst 1.7 cm). `CameraBlendTests` covers the camera's way round the car.

**Crowd against main, the final player (order new, main, main, new), on a busy PC.**

| ms | main `180c1ae` | new `9278089` |
|---|---|---|
| route frame p95 (gate 16.6) | 14.95, 25.79 | 21.35, 16.73 |
| downtown frame p95 | 13.56, 21.11 | 23.92, 16.74 |
| plaza frame p95 | 15.50, 15.23 | 17.30, 14.95 |
| plaza main thread p50 | 4.87, 4.51 | 5.06, 4.95 |
| plaza without crowd, main thread p50 | 3.54, 2.80 | 3.12, 3.17 |

All four runs fail at least one view. The new player's main thread reads 0.1 to 0.5 ms higher on the plaza, the other rows overlap. The spread of one player against itself (15 to 26 ms on the route) is far larger, so two pairs show no regression and cannot rule out a small one.

**The same with the first version, `0d79622`, three pairs (main, new, new, main, main, new).**

| ms | main `180c1ae` | new `0d79622` |
|---|---|---|
| downtown frame p95 | 15.23, 17.84, 18.64 | 19.35, 18.42, 17.05 |
| plaza frame p95 | 16.13, 14.72, 17.82 | 16.62, 32.09, 17.49 |
| plaza main thread p50 | 4.08, 3.31, 5.63 | 5.35, 5.55, 5.71 |
| plaza without crowd, main thread p50 | 3.15, 3.16, 3.50 | 3.67, 3.74, 3.77 |

The new player read higher on the main thread in all three pairs. No code of this lane runs in that route (one null check in `PlayerCamera`), the extra time is spread over every phase of the frame by about a tenth, Unity's own included, and an earlier run of the same code read 3.40 ms. It looks like the PC's state, but three pairs do not prove it.

**Open:**
- **The body still goes into the car's interior parts**: up to 22 cm into the Mote's seat and console, about 9 cm into the Vireo's, 8 cm into the Halden's (measured on the first version's takes, not measured again). The 2 cm limit is for the outside, the glass, the doors and the roof lining.
- **The seated hand reaches the inside lever only at the end of the door's swing** (4.40 to 4.63 s of the take). Before that the open door is out of reach and starts to swing in by itself.
- **Pushing the door shut from outside**, the flat hand's fingertips are 0.5 cm off the metal on average and 1.7 cm at worst; this is measured offline, the smoke logs only the wrist there.
- **Passenger's side takes a second longer than in the browser.** The browser slides the driver through the console to the other seat; here he climbs over it, 1.5 s of the take at 1.5x speed.
- The seat contact comes later in the take than the browser's 3.05 s, because the body first has to clear the door frame.
- The free hand that steadies on the roof or door frame rests a few cm from the browser's point, which is inside the metal.
- Getting into the Vireo, the trailing foot points straight into the car for about 0.15 s and its shoe is hidden behind the trouser leg. The browser's take has the same.
- The car's glass looks milky from outside next to the browser's. This lane did not change it.
- The browser's chase pictures are from another place and lack most of the Vireo; the `compare` strips are the comparison to look at.
- The vehicles kit's `VehicleRig` uses `GetComponent<Rigidbody>() ?? AddComponent<Rigidbody>()`, which fails in the editor (Unity's null is not C#'s). `PlayerCar` works around it; the fix belongs in GameSystems.
- `CarVehicleLeg` still refuses Night Manifest (its Tolvan is in the build since lane car-models, held back by `CarVehicleLeg.HeldBack` until BACKLOG 25) and the two missions that need people.
- Not run: `mission-drive` on MEDIUM and LOW, Linux, an RTX 5090.

### 6.12 Traffic look: whole car meshes, lamp colours, the wait at the red (2026-12-13)

Branch `lane/traffic-look`, player IL2CPP from `180c1ae` against main's `12abf2f`. The cars are built from GameSystems `763c4ec` (branch `lane/traffic-look`, gamesystems-lod-kit 0.6.1). All player runs on the shared RTX 3080 Ti at 2560x1440. Pictures, tables and job ids: [`docs/evidence/traffic-look/`](evidence/traffic-look/README.md).

| Check | Result | Numbers |
|---|---|---|
| No hole or missing part on any traffic car, near and far mesh, four tiers, seven views | **PASS** | Worst view loses 0.35 % of the full model, largest piece 36 cm². Before: Halden near 17.5 % and 6,264 cm², Halden far 34.3 % |
| Signal, brake and tail lamps in their own colours, day and night, four tiers | **PASS** | By day red `#ffc7a6` -> `#f34c3c`, green `#e9fbed` -> `#4ec472`, brake `#ffaf80` -> `#f1322d`. A lit lamp is at least twice as bright as the same lamp unlit |
| `waitedAtRedS` is the time waited | **PASS** | waited / red: HIGH 19.815 / 19.815 s, MEDIUM 25.516 / 25.516, LOW 25.298 / 25.298, MINIMAL 12.712 / 12.712 |
| No clear slowdown | **PASS** | Old against new meshes, paired inside one run: GPU +0.03 ms on HIGH (26 cars, 71,923 -> 121,945 triangles), +0.01 MEDIUM, -0.01 LOW, +0.01 MINIMAL; with four times the cars at most +0.09 ms. Main and render thread differences are noise, draw and SetPass calls equal. `traffic-city` against main's player: frame p95 medians HIGH 7.61 -> 6.72 ms, MEDIUM 6.55 -> 6.62, LOW 5.78 -> 5.55, MINIMAL 4.02 -> 3.92 |
| traffic-city, traffic-drive on four tiers; car-drive Mote and Halden HIGH, Vireo LOW | **PASS** | All exit 0. Entered on red: no; impacts 0; closest box gap 1.397 m |
| Suites | **PASS** | EditMode 101 of 101, PlayMode 81 of 81, node 63 of 63, dotnet Traffic 41, CityData 8, Smoke 8, Crowd 13, all passed; GameSystems lod-kit 86 of 86 |

**Where the panels went.** The GameSystems models are whole. The old exporter did not start from them but from OpenCity's `*_lod2.glb`, old decimated copies in which the Halden's rear door skins, part of its tailgate and the Mote's rims were already missing. The Blender script then drew double-sided panels from one side only, turned the Vireo's tail lamps into trim, and tore the far meshes apart with Decimate. `TrafficMeshes` and Unity lost nothing.

**The fix.**
- gamesystems-lod-kit has a new kind of level, `shell`: what can be seen from outside, as one closed mesh. `tools/traffic/export-cars.mjs` builds the six car files from the full models with it; `car-parts.json` says which material is paint, glass or lamp, and `cars.lock.json` pins the GameSystems commit and every hash. It needs Node only. `export_cars.py` and `occar.py` are gone.
- Near meshes went from about 7,500 to 12,000 triangles, far ones from 1,000 to 2,000. The switch between them (38 m, give or take 6) is as it was.
- **A check for lost panels.** The exporter, a dotnet test and an EditMode test compare each file with the full model in nine views. A second test takes panels away, turns them inside out and cuts slits, and the check has to fail each time.
- **Lamps.** The signals emitted four times their colour and the brake lamps three times, which ACES turns to cream (the left arrow's fault in 6.10). Each now has an emission that lands on its colour after tone mapping. The car paint is a clear coat, 0.1 metallic instead of 0.4: a flat panel in the sun used to bloom over the brake lamp beside it on LOW.
- **The wait.** The route added 2/120 s per decision, and it decides once a frame, so frames longer than 16.7 ms lost time: one run had 12.07 s of a 21.99 s red. `WaitClock` adds game time, the clock the red's length is read from.
- The smoke route `traffic-look` shoots every car and lamp close up, reads the lamps' pixels (exit 7 when a colour is wrong), and with `--parts cost` measures old against new meshes inside one run.

**Open:**
- The notch in the Mote's rear bumper and the body-coloured sheet inside its front wheel arches are in the GameSystems model. The traffic cars are put right by rules in `car-parts.json`; the player's Mote still has both.
- Far meshes are coarse when seen closer than the game shows them: jagged roof rails, a pale patch in one of the Mote's wheel arches.
- Not run on Linux (no linux64 build was made) or on an RTX 5090.

### 6.13 Two-wheelers record: a bicycle and a motorcycle to ride (2026-12-13)

Branch `lane/two-wheel` (with `lane/two-wheel-rider` merged). Evidence: [`docs/evidence/two-wheel/`](evidence/two-wheel/README.md). Kits: GameSystems main `ee4939f`, `com.gamesystems.twowheel/v0.1.2` (new: `TwoWheelSolver`, `TwoWheelAids`, `TwoWheelRig`). Player runs on the RTX 3080 Ti at 1920x1080, IL2CPP build `a4ed199`. An independent check on 2026-12-13 found three faults in the first version (hands and bars jumping at walking pace, a crashed Basalt left standing, a lying rider in the air); they are fixed, each with tests that fail on the old code, and everything below was run again.

Two original designs: the **Tallow** city bicycle (`tallow_city`) and the **Basalt 650** (`basalt_roadster`), 4 LODs each, synthesised CC0 sounds. They stand at 4 spots (`BikeCity`). F gets on and off, W/S and A/D or the pad ride them, and a crash throws the rider, who gets up, picks the bike up and rides on.

| # | Check | Result | Numbers |
|---|---|---|---|
| 1 | Hands on the grips, feet on the pegs or pedals within 2 cm | **PASS** | worst frame of all runs: hand 0.01 cm, foot 1.05 cm |
| 2 | Lean in a steady circle within 5 % | **PASS** | Tallow 0.48 %, Basalt 0.02 %, 3 circles each |
| 3 | Top speed about 27 and near 175 km/h | **PASS** | 26.64 and 174.78 km/h (`jmxmr86q92aa7`) |
| 4 | No tunnelling, NaN or rider pops | **PASS** | 0.0 cm past a wall (hit at up to 31.8 m/s, in PlayMode 45 m/s); NaN 0; largest jump of the hips 0.9 cm, of a hand, foot or the head 3.2 cm, of the thrown rider 0.9 cm, against 5 cm each; bars at most 13.2 rad/s against 13.5 |
| 5 | Crash throws the rider, who gets up and rides again; the bike lies | **PASS** | 19 of 19 crashes of the final runs (6 to 32 m/s): up after 3.7 to 4.1 s, the bike on its side (up.y at most 0.26 in the city). PlayMode: 46 of 46 crashes from 5.2 to 45 m/s, the lying rider at most 1.7 cm over the ground |
| 6 | City ride, 2 bikes x 4 tiers x day and night, real input | **PASS** | 16 of 16, plus the wall at 25.7 m/s; table with jobs, and the runs that failed on the way, in the evidence |
| 7 | Existing smokes, HIGH | **PASS**, one gate red before and after | `car-drive` lap 72.03 s, dent 63.9 cm (`jmxmrznvq3883`); `traffic-drive` waited 26.91 s of a 26.91 s red, impacts 0 (`jmxms1t9m7f34`); `traffic-city` p95 6.58 ms (`jmxmrwiwx3091`); `player-city` p95 6.46 ms (`jmxmryuxl4f4b`); `player-walk` (`jmxmrxmug97fa`). `player-crowd` fails its 16.6 ms gate in some views on this build and on the one before the lane, 4 of 4 runs each |
| 8 | No clear slowdown | **PASS** | `player-crowd` HIGH, 4 runs each of this build and `180c1ae`: frame p50 8.95 against 8.75 ms, p95 13.69 and 13.69, GPU p50 3.01 and 3.05 |
| 9 | Tests | **PASS** | PlayMode 180 of 180 (`umxmprlt2861a`), EditMode 117 of 117 (`umxmpxtv266f4`), node tools 63 of 63. GameSystems dotnet: Core 10, Cover 113, Crowd 34, Missions 58, Traffic 34, TwoWheel 318, Vehicles 61, Weather 24 passed; 0 failed, 17 skipped (TwoWheel 16, Cover 1) |

How it fits in:
- **One physics clock.** A ridden bike owns the 120 Hz scripted clock as `PlayerCar` does, and standing player cars are solved on the bike's steps (since 6.14; before, they slept). Parked bikes are kinematic.
- **F goes to the nearest vehicle.** `EntryClaims` (`OpenCity.Player`) is the seam between the entry systems. `CarEntry` uses it since 6.14.
- **`PlayerMotor` (shared).** The speed kept after a move is at most the speed asked for, so being pushed out of a bike or a car no longer flings the player, and the gait no longer drops from a walk to a stand in one frame at an obstacle.
- **`FootIK` and `StairSense` (shared).** Vehicles (layer 8, so a lying bike too) are no stairs and no slope, and the hips go down to a catch-up step as it lands instead of in its last frame. `player-walk` and `player-city` pass; their pictures look right.

Open:
- **No normal play scene** calls `BikeCity.Install`; the routes compose it, as they do the player and the cars.
- **The Tallow's head lamp does not light the road**, only its lens; the Basalt has the cars' beam and pool. It needs a change in the shared `CityLight`.
- **Nobody is seen lifting the bike.** After a crash it rises by itself when the player gets on.
- **Over a 16 cm kerb the drawn tyre cuts into the edge** (up to 11.9 cm for the Tallow, 8.7 cm for the Basalt) and hangs over the gutter for a moment. Recorded, not gated.
- In a close-up of the lying rider his hair and eyebrows can be missing; the chase view has them. Probably the culling bounds of those meshes; not measured.
- **Not run:** Mint (RX 7900 XTX, linux64) and the RTX 5090. Rides with traffic round the bike (`--traffic`) are not part of the 16.

### 6.14 Cars and bikes in one game: the join of 6.11 and 6.13 (2026-12-14)

Branch `lane/join-1214`: `lane/u5e-entry` (`2ae44dd`) and `lane/two-wheel` (`1ed4f37`) merged onto main `6092dfb`. All player runs are of ONE build, IL2CPP `2e19faf` (`umxnjk4d8827b`), on the shared RTX 3080 Ti, limits unchanged. Pictures: [`docs/evidence/join/`](evidence/join/README.md).

| Check | Result | Numbers |
|---|---|---|
| `car-entry`, three cars, MINIMAL and HIGH | **PASS** | 27 passes each (`jmxnjp3pfb7bc`, `jmxnjtu38d5b3`). Body in the car: walk 0.0, getting in 1.48, getting out 1.67 cm, limit 2 |
| `bike-ride` Tallow HIGH, Basalt LOW | **PASS** | Laps of 545 m in 98.5 s and 555 m in 63.8 s; hand 0.01, foot at most 0.99 cm; into the wall at 5.96 and 13.52 m/s, up after 3.90 and 3.74 s (`jmxnjzo2g30bb`, `jmxnk2zns5c05`) |
| Car to bike to car in one run, `bike-ride --with-car mote_hatch` (new) | **PASS** | Tallow HIGH 4,523 physics steps and 4,523 ticks of the car, Basalt LOW 4,155 and 4,155; in the ride 476 = 476 = 476 and 218 = 218 = 218 (world, bike, standing car); the standing car moved 0.0 mm (`jmxnjnyxv704b`, `jmxnjmozidc99`) |
| `mission-drive`, `car-drive` Mote, `traffic-drive`, `player-city`, `player-walk`, HIGH | **PASS** | `jmxnk5dl0cddc`, `jmxnk7cup537e`, `jmxnk9itjba38`, `jmxnkc5qx4eea`, `jmxnkd0k8514f`, all exit 0 |
| Suites | **PASS** | EditMode 172 of 172 (`umxnkeharf696`), PlayMode 280 of 280 (`umxnkgi7ja005`), node tools 63 of 63, dotnet CityData 8, Crowd 13, Smoke 8, Traffic 41, all passed; `fetch-kits --check` 222 files |

**One F press, one vehicle.** `CarEntry` offers its door distance every frame on foot, acts on F only when it wins, engages for the walk, the take and the drive, and releases only when he is on foot again. Blocked doors, a refusal while the car rolls, a walk given up and a car that disappears all go through the same claim. The prompt shows only when the car would get the press. A walk to the door that makes no headway for 2 s gives up with "Something is in the way." instead of walking on the spot.

**One clock.** `VehicleClock` (`OpenCity.Vehicles`) steps the world at 120 Hz. Cars join it; a ridden bike takes it, and the standing cars are solved, braked, on the bike's steps. `PlayerBike`'s `SleepCars` and its `FindObjectsByType` are gone: the clock is the registry. `CarBikeTests` counts physics steps three ways, hammers F for 25 s between a car and a bike, and lets a Basalt hit the parked car at 23 m/s, which is pushed 1.05 m.

**Two faults of 6.11 found on the way.**
- The hips jumped 4 to 16 cm when a take began. It now starts from the pose on screen and lands at the floor's height (largest jump 0.7 cm).
- At the end of the walk to the Mote's door the left thigh went up to 4.3 cm into its side, depending on the part of the step he stopped in: `FootIK` let go of the shortened step in one frame. The step length now eases back over 0.3 s, and the walk stops 3.5 cm short of its point. 0 of 120 walks over the limit, worst 0.4 cm (`WalkToTheDoorFromAnyStep`).

**`LimbIK` and `RiderSkeleton` both stay.** The first keeps the animated wrist and bend for one hand on a door; the second poses the whole body on calibrated hinges. `EntryClaims` keeps them from ever running on one player at once.

**Background editor confirmed on a real build** (`tools/editor-background.ps1`): `Unity.exe` and its 16 `UnityShaderCompiler.exe` children at BelowNormal with affinity 0xFFF, 12 of 16 threads (`umxnfqnq1d959`); `bee_backend.exe` and `il2cpp.exe` the same (`umxnatyvcc192`).

**Open:**
- **Bikes have no prompt on screen.** In a gap of a metre the bike can be the nearer one, so F takes the bike with nothing said, until he is closer to the car's door. A car's distance is to its door, a bike's to its body.
- On the walk to a car door `FootIK` can drop the hips up to 3.6 cm in one frame. Older than this lane; measured, not gated.
- No frame time comparison with main was made, and `player-crowd` was not run (red on main too).
- Not run: Linux, an RTX 5090, MEDIUM.

### 6.15 The playable session: starting the game plays it (2026-12-15)

Branch `lane/play-session` from the join `9e364c2`, with main `2c67371` merged in. All player runs are of ONE build, IL2CPP `0c53479` (`umxoyaukvb4cd`), on the shared RTX 3080 Ti at 1920x1080, headless on a private desktop through gpu-run, real input through the Input System, limits unchanged. Final zip: `Builds/win64-0c53479f81.zip` (201 MB). Pictures: [`docs/evidence/play-session/`](evidence/play-session/README.md).

| Check | Result | Numbers |
|---|---|---|
| `play-session` HIGH, MEDIUM, LOW, MINIMAL | **PASS** | exit 0 on all four (`jmxoydgs3ea72`, `jmxoz8qgd872d`, `jmxoztwsed1d1`, `jmxp0bz9db0d1`); HIGH again `jmxp2dkat5cce`, exit 0. Each: walk, pause and resume, car, 703 m round the blocks past traffic, out, across the street, motorcycle 2,136 to 2,146 m (up to 51 km/h, 2 origin shifts, 24 tile loads, 0 late frames), off, Corner Courier passed with `CarVehicleLeg`. 0 exceptions, 0 errors, 0 warnings, 0 crashes with traffic, 0 overlap frames |
| Plain start reaches the session | **PASS** | `plain-start` (`jmxp0uqip84d6`): the session `PlayBoot` makes was ready in 3.4 s, W walked 3.91 m, pause opened and closed. `SessionTests.StartingTheGameStartsTheSessionAndASmokeDoesNot` covers the start with no arguments at all (the headless guard wants a `--smoke` on every unattended player, so the one difference from a double-click is that word) |
| `car-entry`, `bike-ride`, `mission-drive`, `traffic-drive`, `player-city`, HIGH, same build | **PASS** | `jmxp0w1no1639`, `jmxp116oz814b`, `jmxp14k560e12`, `jmxp16izncac5`, `jmxp1900a1c45`, all exit 0 |
| Suites | **PASS** | EditMode 187 of 187 (`umxp1a58y0abd`), PlayMode 302 of 302 (`umxp1bzib8d28`), dotnet Crowd 26 of 26 (`umxogyhknc796`, same crowd code) |

**One session, one set-up.** `PlaySession` (`Assets/OpenCity/Session/`) builds the streamed city with its look (`CitySetup`), the player on the sidewalk (`PlayerSpawn`), the crowd, the traffic with actuated signals, the Mote, Vireo and Halden parked at the kerb, both bikes (`BikeCity.Install`), the missions with `CarVehicleLeg`, the HUD, a loading screen and a pause menu (Resume, Quality kept for the next start, Quit). `PlayBoot` starts it when the player has no `--smoke`, and for `--smoke plain-start`. The routes `car-entry`, `car-drive`, `car-look`, `traffic`, `traffic-drive`, `bike-ride` and the player routes call `CitySetup` and `PlayerSpawn` instead of their own copies. How to play: README, "Playing".

**The systems see each other** (`StreetLife`): the traffic gets the player's car or bike, the player on foot, the parked cars and bikes, and the walkers on the carriageway; the crowd gets every vehicle; one junction state (`StreetJunctions`) decides when walkers may step out and when cars may enter. Floating-origin shifts reach all of them; one camera owner at a time; the mission car looks for a free spot; a crashed bike is pushed out of a car's footprint; F needs ground underfoot; the bikes show "F Ride". The city is a slice of 23 tiles and ends at a wall (`CityEdge`).

**Frame cost per system**, HIGH, from the same run (`jmxoydgs3ea72`): each system off for 120 frames between two windows with everything on, three rounds; the middle round, ms at the median frame.

| System | Main thread | Render thread | GPU |
|---|---|---|---|
| City and its look (everything else off) | 3.89 | 2.48 | 1.98 |
| Crowd (1,860 walkers) | 2.59 (2.29 to 3.49) | 1.03 | 0.58 (-2.06 to 1.10) |
| Traffic (26 cars) | 0.58 | 0.05 | noise (-0.42) |
| Player's vehicles (3 cars, 4 bikes) | 0.39 | 0.14 | noise |
| HUD and missions | 0.36 | 0.08 | 0.14 |
| Whole session | 7.01 | 3.94 | |

The three most expensive: the city and its look, the crowd, the traffic. The second HIGH run gave the same order (main 4.07, 2.55, 0.50; vehicles 0.53 there, within the noise of traffic). The GPU deltas are noise on the shared PC; the main thread is the reliable column.

**Frame time** (whole run, p95, frame / main / render / GPU ms): HIGH 17.4 / 8.7 / 4.6 / 4.2, MEDIUM 10.3 / 7.3 / 4.3 / 2.9, LOW 8.0 / 5.6 / 3.1 / 2.2, MINIMAL 6.9 / 4.7 / 2.2 / 1.8. On HIGH the ride, the quietest long stretch, had p95 17.4 ms; the drive 30.9 ms and short phases (getting out 52 ms, mounting 47 ms) are over 33 ms with main thread p95 at 10 ms: the waits are in presentation (`WaitForLastPresentation`, `FinishFrameRendering`, stalls of 500 to 600 ms logged by the meter), on a PC in use. No tier is unplayable on a quiet stretch. Peak memory (total used / GPU): HIGH 1.8 and 2.0 GB / 2.2 GB, MEDIUM 1.7 / 2.0, LOW 1.7 / 1.7, MINIMAL 1.6 / 1.6 GB; GC heap at most 184 MB.

**Faults found on the way and fixed** (each failed a run first): cars that stood 150 s behind walkers who stood still on a crossing, or behind walkers kept from stepping onto it (a walker held up gives up after 5 s; one whose crossing is over no longer holds the junction); the player's car waiting for a protected left that never came (GameSystems traffic 0.2.2 at `2add65b`: a player's car waiting at the line calls every movement of its lane); traffic seeing the player's car by its centre only (now by its corners); a crowd that let no car through any junction; the test rider weaving at cruise speed. The meter now prints a standing car's signal controller: its interval, the stages called, the walk and the last 14 changes.

**Open:**
- **HIGH traffic is the weak spot.** Before the last fixes HIGH failed seven runs in a row on 150-s stands (`h30` to `h37`, 1,860 walkers at the downtown junctions); on this build it passed twice, longest stand 125 and 116 s against the 150-s gate. Walkers who stand still on a crossing during a car's green still hold it (seen in the 60-s logs at `j:303.198:379.579` and `j:152.24:379.579`).
- **The player crossing mid-block ends up against a traffic car** in every tier (`play-08-crossing`): the car's box reaches him and pushes him aside in three of the five runs (`footPushes` 17 frames LOW, 15 MINIMAL, 7 in the second HIGH; 0 in the first HIGH and MEDIUM). Nobody is driven through, but a car should stop short of him.
- **Corner Courier's 160 s ran out** on the first try on HIGH (both runs) and MEDIUM; the test driver passed it on the retry (175 to 187 s from the first try). The drive leg waits at the lights in heavy traffic; on LOW and MINIMAL it passed first time (91 and 134 s).
- Nearest traffic to the player's car -0.12 and -0.10 m on HIGH (boxes touching while both moved slowly), 0 impacts.
- The traffic kit at `2add65b` is on GameSystems `lane/play-left`, not yet on its main.
- No paired comparison with a main build: main has no session to compare. `player-crowd` not run (red on main).
- Not run: Linux/Mint, the RTX 5090 (held), a window on the user's desktop (the README steps are for that).

### 6.16 Junction signals, Danish style (2026-12-16)

Branch `lane/junction-signals`; GameSystems traffic 0.4.0 (concurrent walk per axis, `TurnAfter`, `TrafficAdapter.Crossing(id, way)`) and crowd 0.3.14 (`ICrossingGateDirected`). Walkers cross beside the parallel car green (WALK, flashing clearance, DON'T WALK); turners yield only to walkers their crossing's head lets go; no all-way scramble (all-red between stages 1.3 to 1.6 s). Pedestrian heads (red standing / green walking figure, CC0, on the car material, lit day and night) at both ends of every signalled crossing; smoke route `junction-walk`.
Checks: dotnet Crowd 29/29 (`StreetTests.WalkersCrossBesideTheParallelGreen`: 0 scrambles, 0 step-outs on DON'T WALK), GameSystems traffic 48/48, crowd 36/36. Adjusted, measured: near-walker slide p95 HIGH downtown 1.3 -> 5.0 cm (gate 6 cm: people waiting for one crossing stand where the other's arrive); HIGH (4, 150) longest stand 136 -> 162 s (limit 180; the two arterial junctions 21 m apart want one controller). Open: a push-button only as a model (presses are automatic); the left-turn arrow keeps its protected stage.
Gate (build 6c134c7): EditMode 190/190, PlayMode 303/303; IL2CPP play-session HIGH and MINIMAL ok, 0 exceptions, 316 heads; `junction-walk` HIGH/MINIMAL by day and night at j:303.198:252.679: 8 heads, 0 scrambles, 600-3600 WALK step-outs, nobody still on the crossing over 1 s. No Unity PlayMode test boots the whole city, so the busy-junction checks are the dotnet street suite (five busy junctions) and the `junction-walk` player smoke.

### 6.17 Carjacking traffic cars (2026-12-16)

`lane/carjack`: F at the driver's door of a traffic car going 8 km/h or less (`CarJack`, prompt "F  Steal car", EntryClaims like `CarEntry`) takes it out of the traffic (`TrafficRunner.Take`) and puts a player car of the same model and paint in its place. The player's enter take holds with the door open while a crowd body plays the driver's exit take faster, is dragged clear, stumbles and becomes a fleeing walker of the same look (`CrowdDirector.Join`). The stolen car is an ordinary player car from then on and stays parked where it is left.
No paired jack mocap (reused enter/exit takes); no heat or witnesses yet (#17); boarding a moving car is #46. Tests: `CarJackTests`; session leg `jack` (shots `play-18` to `play-23`).

### 6.18 HUD basics: health, armour, wallet, car status (2026-12-16)

`lane/hud-basics`; GameSystems playerstate 0.1.0 (engine-free `Vitals` HP 100 / armour 40, armour takes up to 65% of a hit; `CrashInjury` from 7 m/s delta-v, 2.2 HP per m/s, at most 40 per crash; `Wallet` from $350; `CashTicker` rolls the counter and pops "+$115"). Top right under the telemetry: cash, then HEALTH and ARMOUR bars (red flash on a hit, red bar at 25% or less); the drive strip adds CAR %, ENGINE (OK / SMOKING / FAILING / ON FIRE / DEAD from the smoke stage) and a 2x2 tyre grid. Only F9 (15 debug damage) and car crashes hurt; at 0 HP health comes back after 3 s until death lands (#14). Damage zones show as the one CAR %.
Gate: dotnet PlayerState 14/14; EditMode 204/204; PlayMode 309/309 (pre-merge), 23/23 focused after merging carjack; IL2CPP play-session MINIMAL ok (F9 94.75/30.25, wallet $465, 0 exceptions); HIGH (two runs, before and after the merge): F9, car HUD and wallet checks ok, 0 exceptions, exit 10 both times on legs this lane does not touch (a traffic car 0.15 m into the parked bike; the new `jack` leg found no steal prompt 23 m from the car), the same classes as the carjack lane's own HIGH runs.

### 6.19 Aim camera and the first three weapons (2026-12-16)

Branch `lane/aim-weapons` (BACKLOG 4-5); GameSystems `com.gamesystems.weapons` 0.1.0 (engine-free `WeaponManifest`, `WeaponSlots`, `AimState`, `ShoulderView` from the web camera.js aim framing). RMB or LT blends PlayerCamera to over the shoulder (boom 4.65 -> 2.45 m, FOV 59 -> 46, about 0.25 s each way), body faces the aim, jog cap; Q or R3 swaps the shoulder; crosshair and a WEAPON box on the HUD. Slots 1/2/3 = kestrel pistol, brant shotgun, corvid rifle (MIT, GameSystems export/weapons, committed via `tools/weapons/import-weapons.mjs`); the wheel and d-pad left/right go round them and holstered; holstered at start; gun on the right palm, right arm (and left on the fore grip) by LimbIK when aimed; LMB/RT is a dry click. No aim, slot change or trigger in a car or on a bike.
Gate (build 0aaae36): EditMode 204/204, PlayMode 308/309 (the 1 was the new wheel test expecting no holstered stop; fixed, the 71 camera/locomotion/weapons rerun 71/71); IL2CPP play-session HIGH and MINIMAL ok, 0 exceptions, with a new `weapons` step (shots 04a-04e) and RMB-in-the-car check. Open: no scope overlay, hip pose is a plain carry, no holster model, full IK is BACKLOG 7.

### 6.20 Firing, gunshot audio, panic and ammo boxes (2026-12-16)

Branch `lane/shooting` (BACKLOG 6, 10, 11, 15); GameSystems `com.gamesystems.weapons` 0.2.0 (tag on `3c22a41`): engine-free `FirearmStats`/`FirearmState` (magazine, reserve, semi/burst/auto, whole-magazine or round-by-round reload, a port of extensions/weapons/state.js), `RecoilState` and `ShotCone` (the browser's combat recoil heat and arsenal.js spread), `GunshotMix` (audio/gunshots mix.js: distance gains, air low-pass, far band-pass pop, sound delay, tier voice limits); dotnet 24/24. Unity: LMB/RT fires (from the hip the gun comes up first, a press waits 0.5 s for it), hitscan from the eye to the crosshair's mark then from the muzzle (cover in between stops it), the shotgun's 9 pellets, camera kick, R or X-while-aiming reloads, an empty trigger clicks and reloads, holstering stops a reload, no firing unless on foot. ShotEffects: crossed-card muzzle flash (point light MEDIUM+), 3 tracers a shot, sparks, scorch decals (HIGH 24, MEDIUM 12, LOW 5, MINIMAL 0). GunshotAudio: the 30 CC0 layer takes (crack/body per bank, mech, street tail; `tools/weapons/import-gunshots.mjs`, sha256 against GameSystems' licences.json, asset ledger CC0-1.0). The ammo strip sits under health/armour. A shot alarms the crowd within its loudness (pistol 35 m, shotgun 50, rifle 46; 8 m where a round lands): `CrowdAlarm` (CrowdData, engine-free) flees them, about 1 in 4 cower (sim mode only until BACKLOG 9); civilian drivers within it get the traffic kit's flee for 12 s and run reds for 6 s (`TrafficRunner.Alarm`). Three ammo boxes by the spawn as the browser's (a magazine per gun). Not yet: damage to people (BACKLOG 8), driver bail-outs (12), NPC and police shooters, saving ammunition.

Gate: EditMode 208/208; PlayMode Weapons, GunshotCrowd, AmmoPickup, HudLayout and TrafficMotion fixtures 26/26 (ammo and reload, 9 pellets, rifle automatic with camera kick, a shot makes walkers within earshot flee, no shot while driving, ammo boxes); IL2CPP build `e54dac3`. Play-session smoke on this PC, HIGH: 0 exceptions, 0 errors, no FAIL; pistol 3 shots, 39 walkers within 35 m, 33 fleeing and 6 cowering, 2 drivers alarmed, 3 decals and 3 spark bursts; rifle 17 rounds held; 1 of 3 ammo boxes taken. MINIMAL: the same, no FAIL; 20 walkers within 35 m, 15 fleeing and 5 cowering, 3 drivers alarmed, no decals (by tier), rifle 5 rounds. The smoke's held trigger counts frames as well as seconds: a screenshot stalls the next frame for about 0.3 s, and a hold timed in game time alone ended after two frames (the rifle seemed to fire only 2 rounds).

### 6.21 Standoffs with the player's vehicle (2026-12-16)

`lane/standoff`; GameSystems traffic 0.5.0. HIGH play-session on main stood 150 s: the test rider ran a slow turn 2.7 m wide into a car waiting at the line (traffic-595, j:597.7:0); the car braked for the bike, the bike pushed into the car, neither ever moved. Now a car stopped by the player's vehicle ("player-car" or its corners, under 0.6 m/s, within 3 m) gives up its junction turn after 1 s (Waited/Granted/Committed cleared: the other approaches go on), honks after 2 s (only if the player faces it, or stands for nothing: not queued behind a car within 12 m, not at a red line), and if the player faces it (head on or across its lane) backs off up to 2.5 m once after 3 s, only into the room behind (1 m to whatever is there). `TrafficRunner.Follow` draws the body going back; `results.json` traffic.reversals. The jack leg used `Collision` (keeps a car from despawning) to hold its car, which drove off on the green (HIGH prompt '' 23 m on): now `Halt`.
Other HIGH exit-10 checks of today: the "traffic car 0.15 m into the player's vehicle" overlaps (hud-high, carjack-high5) were the bot's bike creeping past cars stopped beside it (car 0 m/s, the meter's 2.1 x 0.7 m bike footprint against the 4.5 x 1.9 m box), not a car driving in; not reproduced on main's last run or here, gate kept. carjack-high3/high4 ran on builds before the merged junction/traffic fixes.
Gate (build d23acef): dotnet traffic 51/51; EditMode 208/208; PlayMode focused 48/48 (new `CarBacksOffFromThePlayersBikeHeadOn`: backs 2.50 m, 0 view snaps); IL2CPP play-session HIGH ok (exit 0, 0 exceptions, longest stand 77 s, 0 overlap frames, 2 reversals, carjack ok). Final build (code of 592255d): HIGH ok (0 exceptions, longest stand 102 s: left turns yielding to walkers, no player standoff; 0 overlap frames, min gap 0.38 m, 1 reversal, 178 honks, carjack ok), MINIMAL ok (0 exceptions, longest stand 50 s, 0 overlap frames, 1 reversal, Courier 128 s, carjack ok). No gate loosened.

### 6.22 Small fixes: bus shelters, car radio, bicycle sound (2026-12-15)

1. Bus shelters: the crowd skipped hidden solid boxes, and a shelter's back and end walls are hidden colliders, so walkers went through them. Each shelter is now one crowd obstacle (tagged `shelter`): the box round its back wall and end wall (`CrowdCity.ShelterFootprints`), so walkers go round it or stand clear of it; steering between the thin walls made feet slide (HIGH downtown p95 6.3 cm, over the 6 cm gate). Other hidden colliders stay out; benches, bins, hydrants and lamps already were in. The full dotnet crowd suite passes (32/32; HIGH downtown slide p95 4.5 cm). Tests: dotnet `ShelterTests` (5530 overlaps before, 0 after) and PlayMode `ShelterCrowdTests` (PhysX capsules against the real colliders).
2. Car radio: the browser radio ported. Engine-free schedule and dial in GameSystems `com.gamesystems.radio` 0.1.0 (bit for bit against JS goldens); `OpenCity.Radio.CarRadio` plays it in a car only, live by wall clock, with , . and the d-pad left and right (d-pad right no longer starts a mission while in a car; J does), a 2.6 s station toast, static on tune, crossfade and muffle on HIGH and MEDIUM. The five Apache-2.0 stations (10 ACE-Step tracks) were copied; the placeholder test-signal stations were not. Master and music volume are in the pause menu: master is all game audio through `AutomationMute.SetMasterVolume` (so automated runs stay at 0), music is the radio's gain under it; the radio's mute rule is `AutomationMute.Active`.
3. Bicycle sound: `cy_chain` was synthesised as a 24-harmonic buzz at the tooth-pass rate (65 % of its power under 150 Hz, periodicity 0.95, the car engine loop's profile), so pedalling sounded like a small motor. It is now a roller tick-rattle (gated 2.2 to 8 kHz noise, nothing under 800 Hz) at under half the gain; `tyre_roll` lost its 1200 Hz whine. Parked or resting cars stop their engine source instead of looping it at volume 0. Tests: `tools/tests/two-wheel-audio.test.mjs`, PlayMode `BicycleSoundsLikeABicycle`.

Gate (lane head after merging carjack, HUD and weapons): EditMode 208/208; PlayMode 317/317 at 132345f (before the weapons merge); the full PlayMode after it hit the agent's 2 h cap, and the focused rerun had 97/103 (the 6 that failed were PlayerBikeTests walk timeouts while 3 editors and a smoke shared the machine; a rerun was refused under 40 GB of free disk); dotnet crowd 32/32; IL2CPP play-session HIGH and MINIMAL ok, 0 exceptions. The session route `Halt`s the carjack target (`Collision` only kept it from being culled; it drove off on green and to-jack failed on both tiers); lane/standoff landed the same fix. Two MINIMAL runs broke on traffic flakes at junctions (a motorcycle nose to nose with a car waiting on walkers; a traffic car crossing in front of the player's car). Left: d-pad right is still the weapon wheel and the mission start on foot.

### 6.23 Witnesses and the wanted level (2026-12-16)

`lane/wanted`; GameSystems `com.gamesystems.wanted` 0.1.0 (engine-free port of src/systems/wanted/index.js and life.js witnesses: crime heat, 0-5 stars at 20/52/94/146/205, pending calls per witness, search radius 56 m x 2.2 and 12 s quiet, cool 20/s, vehicle description and broken description). Unity: `OpenCity.Wanted.CrimeReporter` (Report, Carjack, Gunfire, Hit; witnesses: officers in `Units` 33 m / 0.32 s, walkers within 30 m with a line of sight 1.25-1.9 s, a victim within 5 m 2.05 s, gunshots heard within the loudness, half through walls), `CrowdWitnesses` (the caller stops facing the crime, mode `report`; `CrowdDirector.WalkersNear/Witness`), `WitnessGestures` (right-arm IK: point, then phone at the ear until 2.5 s after the call; two other witnesses point), HUD `WantedStars` under the vitals (blink while a call is made, grey while cooling). `CarJack.Jacked` reports carjacks; `PlaySession.OnFired` reports gunfire. For the police lane: `PlaySession.Crime` (Stars, State, LastSeenEngine, Reporting, Units to fill with police, UnitSees) and `Crime.Level` events (ReportPending, Reported, StarsChanged, StateChanged, DescriptionChanged/Broken, Escaped). Nothing saved.
Gate (build ea3d1cf): dotnet wanted 12/12; EditMode 208/208; PlayMode WantedTests 3/3 (walker's call 1.40 s, star at 1.40 s; cooling 13.4 s after the report, clear 14.2 s), HudLayoutTests and CarJackTests 17/17; IL2CPP play-session HIGH ok (pistol: 1 star, carjack: 1 star, a witness on the phone in 19-jack-pull) and MINIMAL ok, 0 exceptions. Left: damage to people (Hit is not called yet), police.

### 6.24 Police: patrols, pursuit, sirens, busted (2026-12-16)

`lane/police`; GameSystems `com.gamesystems.police` 0.1.2 (engine-free over the traffic kit: `PoliceForce` patrols (role "patrol", civilians ignore them), a unit per `WantedQuality.PlayerDemand` sent to the last sighting (the nearest patrol by road first, else traffic.dispatch's lane 40-190 m out), pursuit pace 1.3 running signals with priority, approachLane every 1.2 s aimed 14 m ahead of a fleeing car, `Response` stop 5 m short, arrival 22 m (32 m seen after 6 s; 0.1.1-0.1.2: or stood 6 s in a jam within 120 m, the officer then runs the rest; he gives up beyond 150 m), an officer out at 1.84 m beside a car under 3.2 m/s when the player is on foot or under 1.2 m/s, siren unit = nearest sounding within 70 m, all back on patrol at 0 stars; `PoliceRules` arrest 2.6 m, bail $150, busted 1.9 s; `SirenSound` 640 + 1280 Hz, wail / yelp / hi-lo 5 s each, doppler 0.86-1.15). Unity: `OpenCity.Session.PoliceHost` (officers: crowd bodies in the police look, a capsule without a crowd, 4.3 m/s; busted: car exit, bail, "BUSTED · Bail $N" banner, respawn at the export's police-station walk spot, stars cleared; the units fill `Crime.Units`; siren and scanner beeps synthesised, 3D to 70 m), `TrafficRunner` police look (Halden SUV, catalogue paint 2 at shade 0, light bar child mesh `TrafficMeshes.LightBar`, OCCar lens branch: vertex blue 255, user value bit 8, red / blue at 4 Hz), minimap `BlipKind.Police` / `PoliceAlert` (#fc6972, #fff4dc blink at 650 ms while wanted). The play-session smoke clears the shots' stars after the weapons leg, keeps the police off during the carjack leg (a unit came in seconds and arrested the player leaving the stolen car) and adds a police leg after it (24-police-arrive, 25-police-officer, 26-busted, 27-station). Not done: roadblocks, helicopters, police shooting (22), the browser's spoken scanner clips, a fade on the busted screen.

Gate (40e75ee): dotnet GameSystems.Police.Tests 7/7; EditMode 208/208; PlayMode Police 4/4 (one star dispatches a car that reaches the player, the siren only while responding, busted takes the bail and respawns at the station, stars expire and the units go back on patrol) with Wanted, CarJack, DownedPlayer 12/12; IL2CPP build 74de3fa ok; play-session smoke MINIMAL pass (unit arrived 12.9 s after the dispatch, siren heard, busted $465 -> $315, 0.0 m from the station). HIGH: police leg ran (unit stuck 74 m out on a side street, officer ran, busted, bail, station, 0 exceptions) but the old route check failed with "no siren" because the unit never came within the 70 m siren range; the check now fails only when a unit came within range (324f75a, not re-smoked). Long traffic stands at JS (290.8, 381.3) j:303:379 recur on HIGH runs (also seen on other lanes) and look pre-existing. Rough edges: officers walk through geometry (no navmesh), the in-car bust path has no PlayMode test, synthesised scanner beeps only.

## 7. Slice acceptance vs the browser build (parity first)

Both clients run on the same machine (RTX 3080 Ti, 1440p unless the tier says otherwise) on the same scripted route: walk 200 m, enter the car, drive the arterial loop through traffic, crowd on the sidewalks, a sunset-to-night time skip, rain at dusk, finish at the mission drop. Runs go through the farm one at a time. Warm-up is 300 frames and the run captures ≥ 3,000 frames. Each run is done 3 times and the median is kept. Each Unity tier is compared against the browser tier of the same name.

### 7.1 Parity checklist (all must hold)

Every system that works in the browser build on that route works in Unity, checked by the smoke harness with real input:
- city at real scale (U1 checks), walking, entering/exiting and driving each of the 3 cars;
- traffic obeying signals and the crowd on sidewalks, at counts ≥ the browser's on the same tier;
- day/night with realtime sun and moon and moving shadows, sky, streetlights, window lights and car lights at night;
- rain with wet surfaces and wet grip;
- the mission completes, HUD and minimap work.

### 7.2 Numbers

| Metric | Unity HIGH | Unity MEDIUM | Unity LOW | Unity MINIMAL | Relative to browser (same tier) |
|---|---|---|---|---|---|
| Frame time p50 (whole frame) | ≤ 16.6 ms, GPU ≤ 9 ms | ≤ 16.6 ms, GPU ≤ 6 ms | GPU ≤ 4 ms | GPU ≤ 3 ms | ≤ the browser's p50 |
| Frame time p95 | ≤ 16.6 ms | ≤ 16.6 ms | ≤ 16.6 ms | ≤ 16.6 ms | ≤ the browser's p95 |
| Hitches > 33 ms | ≤ 1 per minute | ≤ 1 per minute | ≤ 1 per minute | ≤ 1 per minute | ≤ the browser |
| VRAM peak (Gfx Used) | ≤ 7 GB | ≤ 5 GB | ≤ 3.5 GB | ≤ 2.5 GB | Reported |
| Process RAM peak | ≤ 9 GB | ≤ 7 GB | ≤ 6 GB | ≤ 5 GB | ≤ the browser tab (GPU process + renderer) or within 1.5x, reported side by side |
| Cold start to control | ≤ 30 s | — | — | — | Reported |
| Visible walkers / simulated cars | 60 / 35 | 40 / 25 | 25 / 15 | 15 / 10 | ≥ the browser |

The browser numbers come from its existing perf harness via gpu-run, on the same route and the same day. Unity numbers come from a release build's `results.json`.

### 7.3 Blind visual review rubric

- **Pairs:** 12 matched pairs (same anchor, camera, time of day and weather): 4 day, 4 dusk, 2 night, 2 rain. Unity HIGH vs the browser's HIGH, plus a 4-pair spot check at MEDIUM. File names are randomised, and the side of each image is shuffled.
- **Reviewers:** 3 vision-model reviewers (separate sessions, no project context), plus the owner as the final reviewer.
- **Each image is scored 1 to 5 on:**
  1. Scale and proportion read (real-sized buildings and streets).
  2. Lighting: sun and shade, shadows, dusk, night lighting.
  3. Materials and surfaces (wet roads, glass, paint).
  4. Life and density (traffic, crowd, props).
  5. Coherence (no pop-in, clipping, artefacts or obviously fake parts).
- **Pass:** Unity is preferred or rated equal in ≥ 8 of 12 pairs (most pairs), and in no category is Unity's mean below the browser's mean by more than 0.25.
- **Max 3 rounds.** After each failed round the lowest category goes back to its lane, with the reviewer notes. If round 3 fails, stop and take the result to the owner. Do not add a fourth round.

### 7.4 Done means

All of the following hold:
- §7.1 parity checklist passes on all four tiers.
- §7.2 holds on all four tiers.
- §7.3 passes.
- Every lane's acceptance check is green on the farm.
- The licence scan is clean and `check-asset-store.mjs` finds no Asset Store content or references.
- A player-perspective review (real input, chase-cam shots on every tier) has been done.

---

## 8. Risks and owner questions

### 8.1 Risks (handled inside the plan)

| Risk | Mitigation |
|---|---|
| URP without baked GI looks flatter than the long-term target (street canyons, interiors of arcades) | Parity is the slice bar; SSAO, sky-driven ambient, reflection probes and emissives carry the look; GI is the first "Later" item (§9) |
| URP has no camera-relative rendering | Floating-origin rebase at 768 m (U1), tested numerically |
| Many streetlights vs realtime light cost | Capped light pool per tier plus emissives; pool cost measured in U3 |
| Realtime reflection probe re-render cost | Time-slicing per tier, sky-probe-only on MINIMAL; cost measured in U3 |
| The licence limits editor parallelism (one machine at a time; build machines need their own licence; instance count unverified) | Slot semaphore sized 3 (owner decision 2026-12-10; `slots.json` drops it to 2), code-first lanes, and `dotnet test` for cores; owner Q1 |
| Slot Libraries fill C: | Free-space guard (≥ 50 GB) in `unity-run.mjs`, sizes measured in U0 |
| Asset Store content leaks into the public repo | Ignored `Assets/AssetStore/`, pre-commit and CI check, GUID-reference check, CC0 fallbacks required |
| Generated scenes and meshes bloat git history | Treated as build outputs keyed by export + generator hash (§4.2) |
| JS and C# drift | Data contracts, goldens in CI on both sides, a hash-locked city export |
| Asset authoring, not code, sets the pace | U2 starts on day 1 after U0; carkit FBX target |
| Jolt to PhysX changes how the cars feel | U5 lap-time and contact checks against the browser |
| Library size and cold imports | Warm slots, the Accelerator, sizes measured in U0 |
| CharacterCreator GPL relicense | Only CC0 assets and the MIT snapshot `dc664c07` |
| All perf numbers are estimates | U0 and U9 measure them; budgets are re-set once, after U0 |

### 8.2 Questions still open for the owner

Answered on 2026-12-09 and removed: pipeline (URP), repo (`kblood/OpenCityUnity`, MIT), disk (`C:\UnitySlots` with a 50 GB guard), kits (GameSystems `unity/`), player car (Mote, Vireo, Halden; no Aster). Answered on 2026-12-10: the browser client's role (question 2) and the slot count (3; question 1's licence terms stay open). Answered on 2026-12-11: the pavement matches the browser's clean pale paving (§6, U2 follow-up), and the 14 cover questions (all recommended defaults accepted). The cover system's own 14 questions are in OpenCity `docs/COVER_PLAN.md` §14 (see §6).

1. **Licence for agent jobs and seat.** Personal or Pro, and does the project meet the $200k rule? Unity says build machines need a separate licence. Is running agent batchmode tests/builds on the seat's own PC acceptable under the terms, or should a Build Server licence be bought before agent lanes start? The allowed number of concurrent instances is not stated in any Unity source.
2. ~~**Browser client role later.**~~ **Answered 2026-12-10:** maintenance-only. No new features; OpenCity `master` stays the source of truth for goldens, the city export and parity checks (§1).
3. **Target-hardware proof.** MINIMAL/LOW/MEDIUM claim GTX 1060 / 1660 / RTX 3060 class but the farm has no such card. Buy or borrow one, or accept "3080 Ti proxy only" for the slice?
4. **Linux module.** Install the Linux build module through Unity Hub so the Mint XTX can run Linux players? (Also: are the MSVC C++ build tools installed for Windows IL2CPP?)
5. **Absolute realism bar, later.** §7.3 compares Unity against the browser build, which suits parity. When GI and the realism push start, add an absolute bar (reviewers score realism against a written description of the target look, never against screenshots of any existing game)?

---

## 9. Later (not in the slice)

- **GI:** Adaptive Probe Volumes in URP (Light Probe System = Adaptive Probe Volumes, SH L1/L2, Enable Streaming) with sky occlusion so the sky term follows the clock, the sun kept out of the bake, and possibly "unlit"/"lit" lighting scenarios for night bounce. Measure bake time and disk per section first; note that APV disk streaming and scenes in AssetBundles/Addressables are mutually exclusive, which constrains §3 Streaming once APV is on.
- Screen-space GI or a realtime GI option if Unity ships one for URP; ray tracing only if URP gains it.
- Deferred+ vs Forward+ A/B for dense night scenes.
- DLSS/FSR2+ through a vendor plugin if STP is not enough.
- An ULTRA tier above HIGH for the 5090.
- Owner's Asset Store packs as optional local overrides (§4.6).

---

## Review changes

### Revision 2026-12-10 (all in on Unity)

1. §1: the owner's all-in decision. The browser build is maintenance-only; OpenCity `master` stays the source of truth for goldens, the city export and parity. §8.2 Q2 answered; §5.2's "browser first" rule ends.
2. §4.4: 3 editor slots. s3 was seeded warm from s2 with the new `unity-run --seed-slot` and proven (first job ready in 88.3 s, next in 13.4 s).
3. §6: U2 split into U2a (kit, street furniture, decals, tier volumes) and U2b (facade Shader Graph: interior mapping, window emissives, wet layer). The running U2 lane keeps its scope; the split governs follow-up only.
4. §6: U7 split into U7a (player locomotion and foot IK, starts now on a stub scene) and U7b (crowd, after U1 and U2a).
5. §6: early dotnet-only cores U6-core (IDM, MOBIL, junctions, SIG-1's actuated signals) and U8-core (mission runner and JSON export goldens); U6 and U8 keep their Unity acceptance.
6. §6: cover lanes CV (`com.gamesystems.cover`, K1 core now) and CV-U (Unity integration after U7a and U7b), with the list of parts that wait for COVER_PLAN's open questions.
7. §6: critical path re-counted from 2026-12-10 with U0 and U1 done: U2a → U7b → U9, about 19 lane-days, about 4 weeks with review rounds. The slice total stays about 90 lane-days as estimated; cover adds about 10.

### Revision 2026-12-09 (owner's choices)

1. HDRP replaced by URP 17.3 (Forward+, GRD, Render Graph, STP/FSR 1.0, URP decals, Volumes). Upscaling options checked in the 6.3 URP asset reference; DLSS is not a URP asset option.
2. APV, lighting scenarios, SSGI, RT and the path tracer removed from the slice; lighting is realtime sun/moon with cascades, procedural sky, realtime reflection probes, emissives, a capped light pool and fog. GI moved to §9.
3. Tiers are MINIMAL/LOW/MEDIUM/HIGH like the browser, each a URP Pipeline Asset plus Volume profile; budgets re-derived (estimates).
4. §7 is parity first: a parity checklist, numbers against the browser per tier, and a blind review where Unity must be preferred or equal on most pairs. GI rubric items removed.
5. U3 renamed and shrunk to 7 days; U2 to 14; total about 90 lane-days; critical path now U0 → U1 → U5/U7 → U5e → U8 → U9, about 34 lane-days with U7's player locomotion started on a stub scene (38 without), so still about 6 to 7 weeks.
6. §4: public `kblood/OpenCityUnity`, `C:\UnitySlots` with a 50 GB guard, Asset Store local-only policy, kits in GameSystems `unity/`.
7. Cars: Mote hatch, Vireo coupe, Halden SUV; Aster removed.
8. §8.2 trimmed to the five questions still open.

### Adversarial review, 2026-12-09 (HDRP draft; items that still apply)

Claims checked against Unity docs by web search; nothing was run in Unity.

1. §3 Vehicles: "100 to 120 Hz for the player car" is not possible per body in Unity (one global fixed timestep). The plan offers global 100 Hz or a sub-stepped solver at 50/60 Hz.
2. §3.1: the CPU budget is split into main ≤ 10 ms and render ≤ 8 ms. The 3080 Ti is only a proxy for lower tiers, and bench runs get the machine to themselves.
3. §4.1: an asmdef is not a csproj. Hand-written `dotnet test` projects outside Unity-visible folders; Core is double-precision with no Burst.
4. §4.2: LFS revisit threshold 1 GB; full-resolution textures go to Release assets; generated tile scenes and meshes are build outputs; the orphan-`.meta` GUID trap and a fetch-before-editor rule.
5. §4.4: the slot `git clean` excludes fetched and generated content; the "3 instances per seat" claim is unverified, so slots default to 2; build machines need a separate licence.
6. §4.6: credits attribution unverified; $200k limit and optional splash screen verified; MPFB GPL-vs-CC0 notes; Unity Companion Licence packages.
7. §2.3: the allowed OpenCity changes (exporter, golden generators, browser bench route, farm job kinds) are listed.
8. §5.2/U4: golden tolerance 1e-6 per step, 1e-4 for whole chaotic runs.
9. §6: U3w and U5e split out; screenshot-only checks got numeric checks; U6 red-light wording made consistent; U0 gained IL2CPP and a fact check.

Superseded by the revision: the HDRP pipeline row, APV/scenario GI, the Build-Settings-only streaming rule (now only relevant once APV arrives, §9), HDRP upscaling rules, the RT/ULTRA tier, and the D: disk numbers.
