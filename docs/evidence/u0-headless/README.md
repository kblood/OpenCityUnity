# U0-headless: player smokes without a window or a focus change

Player smokes on the editor PC used to open a visible window and take the focus. They now run **headless** by default
through `node scripts/gpu-run.mjs --local` (OpenCity), on the real GPU, with real Input System device events.
`--windowed` after `--` keeps the old visible window for perf benches.

## How headless works

1. **gpu-run** adds `--offscreen` after `--` to each player step that does not say `--windowed`. It spawns each step
   itself through `scripts/lib/hidden-steps.mjs`, with no shell and with `windowsHide` (SW_HIDE). cmd.exe does not pass
   SW_HIDE on: a job run as `cmd /c a && b` still showed visible windows.
2. **SmokeWindowGuard** runs before the first frame. The player shows its window itself once that frame is drawn: in a
   probe it was visible for about 0.2 s and became the foreground window. The guard:
   - subclasses the `UnityWndClass` window and clears `SWP_SHOWWINDOW` in `WM_WINDOWPOSCHANGING`;
   - refuses activation with a thread CBT hook;
   - hides any window that is visible anyway.

   Every run below logged `blockedShows 1` and `blockedActivations 1`, with nothing hidden after a show. The guard also
   works when the player is started without SW_HIDE, which is what farm runners on older code do.
3. **SmokeDisplay** redirects the base cameras to a 1920x1080 sRGB RenderTexture and renders them each frame with
   `RenderPipeline.SubmitRenderRequest`. Unity's render loop skips the cameras of a hidden window. Shots are read back
   from that texture.
4. **Input** is set to `InputSettings.backgroundBehavior = IgnoreFocus` and `Application.runInBackground` at runtime. No
   ProjectSettings change is needed.

These approaches were rejected:

- **`-batchmode`.** The player logs `Forcing GfxDevice: Null`, so 0 draw calls and nothing renders.
- **`--headless` as the harness flag.** The Unity player reads `-headless`/`--headless` anywhere on its command line,
  even after `--`, as batch mode on the Null device.

The farm allow-list now refuses all of these words, before or after `--`.

## Setup

- **Build:** Mono build `win64-ca6984fd87`.
- **Machine:** RTX 3080 Ti, D3D12, 1920x1080, U1 frame counts.
- **Jobs:** 6 gpu-run jobs, each with 4 steps (one per tier).
- **Sampling:** `tools/window-watch.mjs` ran alongside, sampling every 100 ms:
  - `EnumWindows` and `IsWindowVisible` for the player's top-level windows;
  - `GetForegroundWindow` (no window titles recorded).

## Results

| Check | MINIMAL | LOW | MEDIUM | HIGH |
|---|---|---|---|---|
| street / topdown / rebase headless, exit | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 |
| Topdown capture (3072x2304), headless vs windowed | byte-identical | byte-identical | byte-identical | byte-identical |
| Street shot, mean abs diff / pixels > 8 of 255 | 1.93 / 0.04% | 1.93 / 0.02% | 1.32 / 0.77% | 1.27 / 0.69% |
| minimap-compare, headless (kerb runs within 0.5 m) | 111/111 | 111/111 | 111/111 | 111/111 |
| Rebase walker crosses 768 m, headless: shifts, worst jump | 1, 0.022 mm | 1, 0.011 mm | 1, 0.011 mm | 1, 0.022 mm |
| Same, windowed | 1, 0.011 mm | 1, 0.011 mm | 1, 0.011 mm | 1, 0.011 mm |

Window and focus samples per job ([watch/](watch/)):

| Job | Players seen | Visible player-window samples | Player took the foreground | Foreground switches while a player ran |
|---|---|---|---|---|
| headless street | 4 | 0 | no | 18, none by the player (other processes' console windows and the desktop user's browser) |
| headless topdown | 4 | 0 | no | 0 |
| headless rebase | 4 | 0 | no | 0 |
| windowed street / topdown / rebase | 4 / 4 / 4 | 112 / 104 / 182 (expected) | no | 0 |

### Pixel parity

- **The topdown capture is byte-identical in both modes.** It is the orthographic image that minimap-compare reads. The
  route's camera draws it into its own texture, so the display path does not touch it.
- **Street shots differ slightly.** The windowed shot comes from the back buffer and the headless one from the
  RenderTexture. They differ by a mean of 1.3–1.9 of 255, and at most 0.8% of pixels differ by more than 8. Headless
  mean luma is about 1 higher.
- **The 1920x1080 topdown view differs a little more.** Mean diff is 1.7–2.3, with up to 5.9% of pixels over 8. It is
  the only one of the three images with fine high-contrast detail.
- **The causes are not proven.** The likely causes are frame-dependent temporal effects and dithering, and when in the
  frame each read happens.
- **The tolerance used is mean ≤ 2.5 and ≤ 6% of pixels over 8.** The overlay check that matters, minimap-compare, gives
  the same 111/111 kerb runs and 0.000 m offsets as U1.

### Timing

- Headless frame times are not comparable to windowed ones, and `ms.gpu` reads 0 because nothing is presented.
- Street p50 was 14–28 ms headless against 3–5 ms windowed; the manual submit path and a hidden window are both
  throttled.
- Perf benches must use `--windowed`. The rebase walker's travel depends on real time: headless 73–112 m, windowed
  60–98 m. It crossed on every run.

## Files

- [smoke/](smoke/): `results.json` of all 24 runs. It includes `display.mode`, `display.guard`,
  `display.windowVisibleSamples` and `input.backgroundBehavior`. It also has the rebase `city.json` files and
  thumbnails.
- [parity.json](parity.json): image differences, headless vs windowed.
- [minimap/](minimap/): minimap-compare on the headless topdown captures.
- [watch/](watch/): window-watch summaries, without process names or titles.
