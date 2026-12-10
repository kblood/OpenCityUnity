# U0-headless-2: no lost foreground, windowed colours, one refusal message

Follow-up to [U0-headless](../u0-headless/README.md). Three fixes:

1. **Focus.** On an idle desktop the foreground became NULL while a headless player ran.
2. **Colour.** Headless street shots were 1.3–1.9 of 255 off the windowed ones.
3. **Refusals.** `gpu-run --artifact` hid why a step was refused.

## 1. The lost foreground

### Cause

The desktop had been idle longer than the foreground lock timeout (200 s, `SPI_GETFOREGROUNDLOCKTIMEOUT`), so any process
may take the foreground. The player activates its window on start-up:

- Windows moves the foreground to the player's thread **before** the CBT hook sees `HCBT_ACTIVATE`.
- `SmokeWindowGuard` then refuses the activation, so no window is active.
- `GetForegroundWindow` stays NULL until the player exits.

Baseline, the U0 path on the idle desktop ([watch/base0-old-path.json](watch/base0-old-path.json)): the foreground went
to NULL while the player was starting and stayed there until another process took it. An in-process guard cannot prevent this. By
the time any hook in the player runs, the foreground has already moved.

### Options measured

| Option | Foreground on the idle desktop | Shots |
|---|---|---|
| U0: hidden window on the user's desktop plus the in-process guard | NULL while the player runs | off-screen texture, colour off by 1.3–1.9 |
| Private desktop, player still draws off-screen (`OPENCITY_SMOKE_OFFSCREEN=rt`) | untouched | off-screen texture |
| **Private desktop, player draws its own window (chosen)** | untouched | the back buffer, exactly as windowed |

### How the chosen option works

gpu-run (`scripts/lib/private-desktop.ps1` in OpenCity) starts each headless player step on its own desktop,
`OpenCitySmoke-<launcher pid>`, in the user's window station:

1. `CreateDesktop`, then `CreateProcess` with `STARTUPINFO.lpDesktop` and the process suspended.
2. The process is put in a kill-on-close job, then resumed.

Windows keeps the foreground and activation per desktop, so whatever the player does to its window never reaches the
user's desktop. Nothing is hooked and nothing is hidden.

Because the window is real and on screen on its own desktop, the player renders through the normal loop and the shot is
the back buffer. In the player, `SmokeDesktop` sees the `OpenCitySmoke-` desktop name. `SmokeWindowGuard` and
`SmokeDisplay` then stay off. results.json records `display.desktop` and `display.renderedBy: "window"`.

`windowVisibleSamples` counts samples on the private desktop, which the user cannot see.

### Fallbacks

The U0 path (hidden window, guard, off-screen texture) stays in place for two cases:

- `OPENCITY_PRIVATE_DESKTOP=0`;
- a player started on any other desktop.

### Results

25 headless launches on the idle desktop, 1920x1080, RTX 3080 Ti, D3D12 (watch samples every 100 ms, [watch/](watch/)).
Desktop idle time was over 80 minutes, so the idle case was live throughout.

| Job | Routes x tiers | NULL foreground | Foreground to the player | Player windows on the user's desktop | Exit |
|---|---|---|---|---|---|
| h1, h2 | street x4 | 0 | 0 | 0 | 0 |
| h3 | topdown LOW/HIGH, rebase LOW/HIGH | 0 | 0 | 0 | 0 |
| h4 | player-walk x4 | 0 | 0 | 0 | 0 |
| h6 | street MEDIUM/HIGH, `--capture-fps 60` | 0 | 0 | 0 | 0 |
| h7 | street x4, `OPENCITY_SMOKE_OFFSCREEN=rt` | 0 | 0 | 0 | 0 |
| h9 | street MINIMAL/HIGH, rebase MEDIUM (final build) | 0 | 0 | 0 | 0 |

- **Other foreground changes.** 12 happened while these players ran, all caused by other processes (console windows of
  other jobs, a sync client).
- **Input.** player-walk and rebase pass with real Input System device events (`QueueStateEvent`, `IgnoreFocus`):
  - rebase crosses 768 m with 1 shift and a worst walker jump of 0.011 mm;
  - the player-walk chase-cam shots show walk, stairs, turns and sprint.
- **Frame times are now comparable to windowed.** Street p50 at MINIMAL / LOW / MEDIUM / HIGH:
  - headless: 2.35 / 3.19 / 3.94 / 5.26 ms;
  - windowed: 2.44 / 2.68 / 3.78 / 4.70 ms.

  Under U0, headless frame times were throttled to 14–28 ms.

## 2. Colour

### Results

Street view, 1920x1080, mean absolute difference of 255 / % of pixels over 8 ([parity.json](parity.json)):

| Pair | MINIMAL | LOW | MEDIUM | HIGH |
|---|---|---|---|---|
| headless (private desktop) vs windowed | **0.000 / 0%** | **0.000 / 0%** | 0.29 / 0.66–0.73% | 0.26 / 0.69–0.70% |
| windowed vs windowed (3 runs) | – | – | 0.22–0.31 / 0.36–0.84% | 0.24–0.25 / 0.44–0.59% |
| mean of 3 headless vs mean of 3 windowed | – | – | **0.20 / 0.38%** | **0.19 / 0.43%** |
| off-screen fallback (B10G11R11) vs windowed | 0.92 / 0% | 0.92 / 0% | 0.24 / 0.48% | 0.25 / 0.56% |

- **MINIMAL and LOW are byte-identical.**
- **MEDIUM and HIGH use STP.** STP is temporal, so a single shot varies from run to run even windowed, by up to 0.84% of
  pixels over 8. With `--capture-fps 60` the variation is the same (h6 vs w6: 0.78% / 0.75%).
- **Systematic difference.** Pixels that differ in every headless/windowed pairing but are stable within each group are
  0.001% at MEDIUM and 0.020% at HIGH. Averaged over 3 runs per mode, the target (mean ≤ 0.5, ≤ 0.5% over 8) holds at all
  4 tiers.

### Fallback cause and fix

The off-screen fallback was 1.9 too dark. URP uses a camera's target texture as its internal colour buffer, so the 8-bit
target clamped HDR before bloom and tonemapping (white walls 228 instead of 240).

The target is now B10G11R11, read back through an sRGB blit. A residual -0.4 / -0.7 / -1.6 (RGB) remains, from the
format's short blue mantissa. An RGBA16F target was 1.2–1.8 too bright (h10), so it was rejected.

Also fixed: the fallback started rendering by itself only if the render loop had **never** drawn its cameras. One early
loop frame (h5) left every later frame and the shot black. It now switches when the loop has missed two frames.

## 3. `--artifact` refusals

`gpu-run --artifact` printed a generic "only for Unity player jobs" whenever a step was refused. It now prints the step's
own reason, for example `--artifact: ... Null graphics device`. This is covered in OpenCity `tests/gpu-farm.test.js`.

## Files

- [smoke/](smoke/): results.json and city.json of every run. h* runs are headless, w* windowed; h5 is the black-shot
  run before the fallback fix.
- [watch/](watch/): per-job foreground and visibility counts, restricted to the job's own player pids. Process names and
  titles are not recorded.
- [parity.json](parity.json): all image comparisons.
