# U0 close-out evidence (2026-12-10)

These are the records behind the U0 acceptance record in [`docs/SLICE_PLAN.md`](../../SLICE_PLAN.md) §6.1. Everything here was copied from `test-results/` after each job, with user-profile paths replaced by `~`. Player logs, editor logs and the dotnet TRX file are left out because they name the user. The full-size PNGs stay outside the repo; the `*.thumb.jpg` files are 640x360 copies of them.

Unity 6000.3.27f1, URP 17.3, IL2CPP release player, D3D12, 2560x1440 windowed, 300 warm-up frames, 1,200 measured frames, vsync off.

## Player smokes, build `fe99e59` (artifact sha256 `7f7660ae2c5f…`)

The 5090 ran remote farm job `jmxhbelqy826b` and this PC ran local job `jmxhbfdorb86e`. Both used the same zip from the broker artifact store.

The table shows GPU time in ms as p50 / p95, CPU main thread in ms as p50, and memory as the maximum over the measured frames, in MB. System comes from the `System Used Memory` counter. Gfx is this process's dedicated video memory from DXGI (`gfxSource: dxgi-process-local`), because release players have no `Gfx Used Memory` counter.

| Machine | Tier | Frames | GPU p50 / p95 | CPU main p50 | System MB | Gfx MB | Draw calls | Screenshot | Results |
|---|---|---|---|---|---|---|---|---|---|
| RTX 5090 (DESKTOP-N09QOSU) | MINIMAL | 1200 | 0.097 / 0.101 | 0.39 | 518.2 | 717.3 | 54 | 2560x1440, 100% lit | [n09-minimal](smoke/n09-minimal.results.json) |
| RTX 5090 (DESKTOP-N09QOSU) | LOW | 1200 | 0.124 / 0.127 | 0.40 | 481.2 | 761.9 | 62 | 2560x1440, 100% lit | [n09-low](smoke/n09-low.results.json) |
| RTX 5090 (DESKTOP-N09QOSU) | MEDIUM | 1200 | 0.278 / 0.282 | 0.45 | 583.6 | 1023.4 | 100 | 2560x1440, 100% lit | [n09-medium](smoke/n09-medium.results.json) |
| RTX 5090 (DESKTOP-N09QOSU) | HIGH | 1200 | 0.387 / 0.390 | 0.48 | 511.4 | 1226.5 | 114 | 2560x1440, 100% lit | [n09-high](smoke/n09-high.results.json) |
| RTX 3080 Ti (DESKTOP-4CE4B1R) | MINIMAL | 1200 | 0.309 / 0.328 | 0.86 | 523.2 | 510.1 | 54 | 2560x1440, 100% lit | [pc-minimal](smoke/pc-minimal.results.json) |
| RTX 3080 Ti (DESKTOP-4CE4B1R) | LOW | 1200 | 0.400 / 0.521 | 1.49 | 537.5 | 558.9 | 62 | 2560x1440, 100% lit | [pc-low](smoke/pc-low.results.json) |
| RTX 3080 Ti (DESKTOP-4CE4B1R) | MEDIUM | 1200 | 0.770 / 0.791 | 1.31 | 568.7 | 849.9 | 100 | 2560x1440, 100% lit | [pc-medium](smoke/pc-medium.results.json) |
| RTX 3080 Ti (DESKTOP-4CE4B1R) | HIGH | 1200 | 1.096 / 1.132 | 1.61 | 571.5 | 1073.8 | 112 | 2560x1440, 100% lit | [pc-high](smoke/pc-high.results.json) |

All 8 screenshots were captured from the back buffer (`screenshot.method: backbuffer`) and checked by eye: the sky is at the top, and the shadows get softer from MINIMAL to HIGH. The test scene is tiny, so the frame-time figures only prove that the pipeline works. They are not budgets.

`gfxDxgiBudgetMb` is the largest budget DXGI reports over all adapters, which can include an integrated or software adapter. It is not this GPU's VRAM.

### Problems this close-out found and fixed

- **Hidden window on the 5090.** The 5090 farm runner started every step with `windowsHide` (SW_HIDE). A hidden Unity player keeps its loop running but draws nothing. Farm job `jmxhah87u85cc` ([record](farm/jmxhah87u85cc.json), build `35dbedb`) "passed" with 0 draw calls, 0 ms GPU time and a black back buffer on all four tiers.
  - The OpenCity runner now starts `unity-player` steps with a shown window (OpenCity `49d099d3`).
  - The smoke now fails such runs: exit 6 for nothing drawn, exit 7 for no GPU frame time.
- **No Gfx memory in release players.** `Gfx Used Memory` is never valid in a release player, so Gfx memory now comes from `IDXGIAdapter3::QueryVideoMemoryInfo` (`Assets/OpenCity/Runtime/Smoke/GpuMemory.cs`).
- **Back-buffer capture can fail.** When `ScreenCapture.CaptureScreenshotAsTexture` returns null, the smoke falls back first to a copy of the back buffer in a render texture, then to rendering the main camera into a render texture.
- **Local multi-step player jobs.** gpu-run replaced the unpacked player only in step 1 of a local multi-step player job. It now replaces it in every step (OpenCity `59b9eee8`).

## Editor jobs through `unity-run` (slots `C:\UnitySlots\s1`, `s2`)

| Record | What | Slot | Result | Timing |
|---|---|---|---|---|
| [jmxhb2w7f4ad3](unity-run/jmxhb2w7f4ad3.json), [farm](farm/jmxhb2w7f4ad3.json) | `unity-editor` farm job `Ci.BuildWindows` | s1 warm | exit 0, IL2CPP, `Succeeded`, 0 errors. Player folder 104.6 MB, zip 37.1 MB, report total 1,129,859,403 B with the IL2CPP backup folder | Build 380 s. Ready after 99.5 s because a new script recompiled. |
| [jmxhae314f1bb](unity-run/jmxhae314f1bb.json), [farm](farm/jmxhae314f1bb.json) | Same, build `35dbedb` | s1 warm | exit 0, IL2CPP, player 104.6 MB, zip 37.1 MB | Build 119 s, ready 14.3 s |
| [u0cold2info](unity-run/u0cold2info.json) | `Ci.Info` on an empty slot | s2 cold | exit 0 | Cold import (first refresh) 86.5 s, ready 90.5 s, request to ready 102.9 s. Library 1,633,121,960 B (1.6 GB) |
| [u0editmode1](unity-run/u0editmode1.json), [xml](unity-run/u0editmode1.results.xml) | `-runTests -testPlatform EditMode` | s1 warm | 5 of 5 passed | Ready 54.5 s (scripts recompiled). Library with build caches 4,547,489,064 B (4.5 GB) |
| [u0warm5](unity-run/u0warm5.json), [xml](unity-run/u0warm5.results.xml) | Second EditMode job on a warm slot | s2 warm | 5 of 5 passed | **Request to ready 13.6 s** (ready 13.1 s, editor total 24.1 s) |
| [u0dotnet1](unity-run/u0dotnet1.json) | `dotnet test tools/dotnet/OpenCity.Smoke.Tests/OpenCity.Smoke.Tests.csproj` | none (throwaway checkout) | 8 of 8 passed | 4.5 s |

### Slot guard

[slot-guard.txt](slot-guard.txt) holds the output of the following command, which exited 2:

```
node tools/unity-run.mjs --lane=u0close --simulate-free-gb=10 -- -runTests -testPlatform EditMode
```

`tools/tests/tools.test.mjs` ("unity-run free-space guard refuses under the limit (simulated)") also covers the guard.

### Asset Store pre-commit check

`tools/tests/tools.test.mjs` ("pre-commit hook refuses a tracked dummy file under Assets/AssetStore/") installs the real hook in a temp repo and commits a clean file, which passes. It then force-adds `Assets/AssetStore/Dummy/dummy.txt`. The commit is refused with "Asset Store content is tracked", and the commit count stays at 1.
