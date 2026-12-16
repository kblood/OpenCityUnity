# Engine audio: CC0 recordings instead of synthesis (lane engine-audio, 2026-12-16)

The owner said the engines did not sound like a motor. The car played three sines (`engine-loop.wav`). The motorcycle played a synthetic
parallel twin. Both are now real recordings. All of them are CC0 from BigSoundBank (Joseph Sardin; 0290 and 0291, the car on/off-load ramps, by DenisChardonnet): the public-domain
dedication is on each sound page, the files came over plain HTTPS without an account, and their sha256 is pinned. Each source is
listed in `asset-ledger.json` with its page, file URL, sha256, fetch date and the cut taken from it. The shipped files carry no
brand or model name.

**Offline only.** Nothing was played aloud. The listening was done with waveforms and spectra:
`old-vs-new.png` (`python tools/vehicles/engine-audio-compare.py <old engine-loop.wav> <old mc_engine_low.wav> <out.png>`).

![old vs new](old-vs-new.png)

How to read the PNG:
- **Car idle.** The old loop is three partials with nothing above 150 Hz. The recorded idle has the comb of a 4-cylinder at
  about 820 rpm (27 Hz firing, order-6 line at 82 Hz) and a broadband exhaust and mechanical spectrum up to 10 kHz.
- **Motorcycle.** The old twin was clean pulses that rolled off above 1 kHz. The recording has dense harmonics and real noise.
- **Rpm sweep, 850 to 6000 rpm at full throttle, mixed the way the game mixes it.** The old loop slid one fixed harmonic
  pattern. The new mix keeps the engine's orders on the rpm lines once the on-load layers take over (from about 1900 rpm).
  - From 850 to about 1900 rpm the recordings have no material: the gap between idle and the first rev ramp. The idle loop
    tops out at +30 % (1070 rpm) and the low loop starts at -23 % (1925 rpm). Both are crossfaded with their pitch clamped,
    so the note holds still there. This is heard only when pulling away.

## Pipeline

1. **Cutting the loops.** `tools/vehicles/engine-recordings.py` fetches the sources into a cache by sha256 and cuts them:
   - A harmonic line is tracked through each rev ramp.
   - The part of the ramp near the layer's rpm is time-warped to a steady speed.
   - Grains are joined at correlated offsets, cut to whole 720-degree cycles, and given a crossfaded seam.
   - The output is mono 48 kHz Ogg Vorbis at -14 dBFS RMS.

   The script writes `Resources/CarAudio/car-engine.json` (the runtime table) and `tools/vehicles/engine-recordings.out.json`
   (the per-layer record). Vorbis serial numbers are random, so a re-run gives new file hashes; update the ledger pins with it.
2. **Car (`CarEngineAudio.cs`).**
   - Layers: one idle loop (820 or 1080 rpm), three on-load loops (2500, 3500, 4800) and three off-load loops (2700, 3600,
     4500). Neighbours crossfade at equal power in log rpm.
   - Every source's pitch is clamped to 0.77..1.3 of the rpm it was recorded at.
   - Smoothed throttle blends on load with off load.
   - The starter plays when `Running` turns on and the shutdown when an audible engine turns off.
   - `EngineGain` keeps the old logic: only when the engine runs and the rpm is above 0, with the 0.12 s shift dip.
   - Sources are made on first use. Parked cars never get any.
   - Per car: Mote has idle a; Halden has idle a with pitch scale 0.9 (lower); Vireo has idle b (a throaty idle).
3. **Motorcycle (`two-wheel-audio.json`).**
   - Loops: `mc_engine_idle` (a V-twin idle), `mc_engine_low`/`high` (on throttle, a 75 cm3 bike) and `mc_engine_overrun`
     (closed throttle).
   - Mapping: the Basalt's 1250..9500 rpm becomes the recordings' speed through
     `recRpm = 1250 * pow(rpm / 1250, 0.72)`, and each loop's pitch is clamped to 0.77..1.3.
   - The bicycle has no engine clip. `tools/tests/two-wheel-audio.test.mjs` and `EngineAudioTests` check that.

## Tests

- **PlayMode `EngineAudioTests`.**
  - Pitch and layer rise with rpm (idle, low, mid, high), all pitches stay within the clamp, and a closed throttle switches
    to off load.
  - A running Vireo idles on its own idle loop; switched off, it plays the shutdown, and switched back on, the starter.
  - The motorcycle's recorded loops are in range from idle to redline, and the bicycle has no engine source.
  - Every source is muted, and the run asserts `AudioListener.volume == 0` under AutomationMute.
- **Node.** `tools/tests/two-wheel-audio.test.mjs`.
