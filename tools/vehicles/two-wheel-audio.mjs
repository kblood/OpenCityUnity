#!/usr/bin/env node
// Two-wheel audio: the motorcycle "Basalt 650" and the bicycle "Tallow".
//   node tools/vehicles/two-wheel-audio.mjs   ->  Assets/OpenCity/TwoWheel/Resources/TwoWheelAudio/*.wav + two-wheel-audio.json
// BICYCLE, tyre, brake, crash: CC0, synthesised here, seeded and deterministic. 48 kHz, 16-bit mono (the WAV writer and the sample
// rate are tools/vehicles/engine-audio.mjs's), peaks at -3.4 dBFS. Every loop is built as a PERIODIC signal over a whole number of
// ticks / tooth passes: pulses are added into a circular buffer (tails wrap) and noise is filtered circularly (the buffer is tiled
// three times, the last copy is kept), so sample N is exactly sample 0 and the loop joins without a click (checked by
// tools/vehicles/two-wheel-audio-analyse.py).
// ENGINE (2026-12-16): real CC0 recordings, cut by tools/vehicles/engine-recordings.py into mc_engine_idle/low/high/overrun.ogg
//   (a V-twin's idle, a 75 cm3 bike's on-throttle and closed-throttle notes; sources and cuts in engine-recordings.out.json and
//   asset-ledger.json). The owner found the synthesised parallel twin did not sound like a motor. Those recordings turn far
//   slower than the Basalt's 1250..9500 rpm, so the table maps the bike's rpm onto the recordings' speed with a power law,
//   recRpm = idleRpm * (rpm / idleRpm)^rpmExponent, and plays each loop within -23 %..+30 % of the speed it was cut at.
//   engineLoop() below stays only as the test's yardstick of what an engine's spectrum is (nothing ships from it).
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { RATE, wav } from './engine-audio.mjs';

const ROOT = resolve(fileURLToPath(new URL('../../', import.meta.url)));
export const OUT_DIR = resolve(ROOT, 'Assets/OpenCity/TwoWheel/Resources/TwoWheelAudio');
export const PEAK = 0.675; // -3.4 dBFS
const TAU = Math.PI * 2;

// ---------- seeded noise ----------
function rng(seed) {
  let a = seed >>> 0;
  const u = () => { a = (a + 0x6D2B79F5) >>> 0; let t = a; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
  const g = () => Math.sqrt(-2 * Math.log(u() + 1e-12)) * Math.cos(TAU * u());
  return { u, g };
}
const white = (n, r) => { const x = new Float64Array(n); for (let i = 0; i < n; i++) x[i] = r.g(); return x; };

// ---------- RBJ biquads, applied circularly ----------
function biquad(type, f0, q = 0.7071) {
  const w = TAU * f0 / RATE, c = Math.cos(w), s = Math.sin(w), al = s / (2 * q);
  let b0, b1, b2;
  if (type === 'lp') { b0 = (1 - c) / 2; b1 = 1 - c; b2 = (1 - c) / 2; }
  else if (type === 'hp') { b0 = (1 + c) / 2; b1 = -(1 + c); b2 = (1 + c) / 2; }
  else { b0 = al; b1 = 0; b2 = -al; } // bp, constant 0 dB peak
  const a0 = 1 + al, a1 = -2 * c, a2 = 1 - al;
  return [b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0];
}
function run(y, [b0, b1, b2, a1, a2]) {
  let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  for (let i = 0; i < y.length; i++) { const x = y[i], o = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2; x2 = x1; x1 = x; y2 = y1; y1 = o; y[i] = o; }
}
// zero-phase-free but exactly periodic steady state: tile x three times, filter, keep the last copy
function circ(x, ...filters) {
  const n = x.length, y = new Float64Array(3 * n);
  y.set(x, 0); y.set(x, n); y.set(x, 2 * n);
  for (const f of filters) run(y, f);
  return y.slice(2 * n);
}
const band = (lo, hi) => [biquad('hp', lo), biquad('lp', hi)];

function finish(x, peak = PEAK) {
  let m = 0; for (const v of x) m = Math.max(m, Math.abs(v));
  const k = peak / m, o = new Int16Array(x.length);
  for (let i = 0; i < x.length; i++) o[i] = Math.round(x[i] * k * 32767);
  return o;
}
const rms = (x) => { let s = 0; for (const v of x) s += v * v; return Math.sqrt(s / x.length); };

// ---------- engine (the test's yardstick only) ----------
function engineLoop({ rpm, secs, seed, thumpRatio, thumpTauRel, midGain, midRatio, noiseGain, noiseBand, noiseTauMs, lpHz, drive, mech, second = 0.82 }) {
  const N = Math.round(secs * RATE), r = rng(seed), cycleT = 120 / rpm, fb = rpm / 60;
  const cycles = secs * rpm / 120;
  if (Math.abs(cycles - Math.round(cycles)) > 1e-9) throw new Error(`engine loop ${rpm} rpm x ${secs} s is not a whole number of cycles`);
  const tone = new Float64Array(N), env = new Float64Array(N);
  const L = Math.min(N, Math.round(cycleT * RATE * 1.1)), tauT = thumpTauRel / fb;
  for (let c = 0; c < cycles; c++) {
    for (const [off, a0] of [[0, 1], [0.375, second]]) {
      const amp = a0 * (1 + 0.06 * r.g()), tStart = (c + off) * cycleT + 0.00015 * r.g();
      const s = tStart * RATE, i0 = Math.floor(s), fr = s - i0, ph = r.u() * 0.4;
      for (let k = 0; k < L; k++) {
        const t = (k - fr) / RATE; if (t < 0) continue;
        const att = 1 - Math.exp(-t / 0.0004);
        const v = (Math.sin(TAU * thumpRatio * fb * t + ph) * Math.exp(-t / tauT) + midGain * Math.sin(TAU * midRatio * fb * t) * Math.exp(-t / (tauT * 0.6))) * att * amp;
        const j = (i0 + k) % N;
        tone[j] += v; env[j] += amp * att * Math.exp(-t / (noiseTauMs / 1000));
      }
    }
  }
  const nz = circ(white(N, r), ...band(noiseBand[0], noiseBand[1]));
  const mz = circ(white(N, r), ...band(2200, 6500));
  const x = new Float64Array(N);
  for (let i = 0; i < N; i++) x[i] = tone[i] + noiseGain * nz[i] * env[i] + mech * mz[i];
  const y = circ(x, biquad('hp', 22), biquad('lp', lpHz), biquad('lp', lpHz * 1.6));
  let m = 0; for (const v of y) m = Math.max(m, Math.abs(v));
  for (let i = 0; i < N; i++) y[i] = Math.tanh(drive * y[i] / m);
  return y;
}

// ---------- bicycle ----------
// freewheel ratchet: 36 pawl engagements per wheel revolution, recorded at 180 wheel rpm = 108 ticks/s, 2 s = 216 ticks
function freewheelLoop({ wheelRpm, ticksPerRev, secs, seed }) {
  const N = Math.round(secs * RATE), r = rng(seed), n = Math.round(wheelRpm / 60 * ticksPerRev * secs), step = N / n;
  const tone = new Float64Array(N), nzEnv = new Float64Array(N), L = Math.round(0.02 * RATE);
  for (let k = 0; k < n; k++) {
    const amp = (k % 2 ? 0.8 : 1) * (1 + 0.12 * r.g()), fr = (k % 2 ? 2750 : 3250) * (1 + 0.03 * r.g());
    const s = (k + 0.5) * step + 0.04 * step * r.g(), i0 = Math.floor(s), fo = s - i0;
    for (let j = 0; j < L; j++) {
      const t = (j - fo) / RATE; if (t < 0) continue;
      const v = amp * (Math.sin(TAU * fr * t) * Math.exp(-t / 0.0009) + 0.5 * Math.sin(TAU * 1150 * t + 0.6) * Math.exp(-t / 0.0028) + 0.25 * Math.sin(TAU * 6100 * t) * Math.exp(-t / 0.0004));
      const q = (i0 + j) % N; tone[q] += v; nzEnv[q] += amp * Math.exp(-t / 0.0005);
    }
  }
  const nz = circ(white(N, r), ...band(1500, 9000));
  const x = new Float64Array(N); for (let i = 0; i < N; i++) x[i] = tone[i] + 0.35 * nz[i] * nzEnv[i];
  return circ(x, biquad('hp', 400));
}

// chain at 80 rpm cadence: 44 tooth chainring -> 176 tooth passes per 4 crank revs (3 s) = 58.67 Hz. A real chain is a quiet
// metallic tick-rattle: each roller meeting a tooth is a tiny broadband click (2-8 kHz), not a tone. The first version summed 24
// harmonics of the tooth-pass rate (a sawtooth buzz, 65 % of its energy under 150 Hz) and with its pitch following the cadence it
// sounded like a small engine (owner, 2026-12-15). Here the tooth passes only gate noise: nothing tonal, nothing below 800 Hz.
function chainLoop({ cadence, teeth, secs, seed }) {
  const N = Math.round(secs * RATE), r = rng(seed), revs = cadence / 60 * secs, passes = Math.round(revs * teeth), fRev = revs / secs;
  if (Math.abs(revs - Math.round(revs)) > 1e-9) throw new Error('chain loop needs whole crank revolutions');
  const step = N / passes, env = new Float64Array(N), L = Math.round(0.004 * RATE);
  for (let k = 0; k < passes; k++) {
    // roller clicks: uneven strength, a little timing jitter, a louder pair once per crank turn (the power stroke takes up slack)
    const crank = (k % teeth) / teeth, stroke = 1 + 0.35 * Math.pow(Math.abs(Math.sin(Math.PI * 2 * crank)), 4);
    const amp = stroke * (0.55 + 0.45 * r.u()), at = (k + 0.5) * step + 0.06 * step * r.g(), i0 = Math.floor(at);
    for (let j = 0; j < L; j++) env[(i0 + j) % N] += amp * Math.exp(-j / RATE / 0.0007);
  }
  const click = circ(white(N, r), ...band(2200, 8000)), hiss = circ(white(N, r), ...band(1200, 6000));
  const x = new Float64Array(N);
  for (let i = 0; i < N; i++) {
    const t = i / RATE, wob = 1 + 0.15 * Math.sin(TAU * fRev * t + 1);
    x[i] = wob * (click[i] * env[i] + 0.12 * hiss[i]);
  }
  return circ(x, biquad('hp', 800), biquad('hp', 800));
}

// tyre roll on asphalt: broadband hiss with a mid peak, slow texture modulation, no tone; recorded at 8 m/s
function tyreLoop({ secs, seed }) {
  const N = Math.round(secs * RATE), r = rng(seed);
  const a = circ(white(N, r), biquad('hp', 180), biquad('hp', 180), biquad('lp', 2600), biquad('lp', 4200));
  const pk = circ(white(N, r), biquad('bp', 950, 1.6));
  const hiss = circ(white(N, r), biquad('hp', 3000), biquad('lp', 9000));
  const tex = circ(white(N, r), biquad('lp', 14), biquad('lp', 14)), tz = rms(tex);
  const x = new Float64Array(N);
  for (let i = 0; i < N; i++) {
    const m = 1 + 0.3 * tex[i] / tz;
    x[i] = (a[i] + 1.4 * pk[i] + 0.25 * hiss[i]) * Math.max(0.2, m);
  }
  return x;
}

// brake rub: gritty band noise around 2.4 kHz, with a faint pad squeal underneath
function brakeLoop({ secs, seed }) {
  const N = Math.round(secs * RATE), r = rng(seed), nz = circ(white(N, r), biquad('bp', 2400, 1.4)), wide = circ(white(N, r), ...band(700, 4500), biquad('lp', 4500));
  const gz = circ(white(N, r), biquad('lp', 30)), g = rms(gz), x = new Float64Array(N);
  for (let i = 0; i < N; i++) {
    const t = i / RATE;
    x[i] = (nz[i] + 0.2 * wide[i]) * Math.max(0.3, 1 + 0.5 * gz[i] / g) + 0.4 * Math.sin(TAU * 2410 * t) * (0.6 + 0.4 * Math.sin(TAU * 1.5 * t)) + 0.16 * Math.sin(TAU * 3620 * t + 1);
  }
  return x;
}

// crash: one shot (not a loop), usable by both bikes: body thud, metal clank, scrape along the road
function crashOneShot({ secs, seed }) {
  const N = Math.round(secs * RATE), r = rng(seed), x = new Float64Array(N);
  let phase = 0;
  const sz = circ(white(N, r), ...band(1400, 7000)), st = circ(white(N, r), biquad('lp', 40)), sg = rms(st);
  const parts = [[412, 0.22, 0.6], [987, 0.15, 0.5], [1630, 0.1, 0.4], [2410, 0.08, 0.3], [3340, 0.06, 0.25]];
  for (let i = 0; i < N; i++) {
    const t = i / RATE, att = 1 - Math.exp(-t / 0.0003);
    phase += TAU * (45 + 95 * Math.exp(-t / 0.05)) / RATE;
    let v = 1.0 * Math.sin(phase) * Math.exp(-t / 0.1);
    for (const [f, tau, a] of parts) v += a * Math.sin(TAU * f * t + f) * Math.exp(-t / tau);
    const sc = t > 0.05 ? Math.exp(-(t - 0.05) / 0.4) * Math.max(0, 0.9 + 0.6 * st[i] / sg) : 0;
    v += 0.9 * sz[i] * sc;
    x[i] = v * att * (t > secs - 0.08 ? 0.5 + 0.5 * Math.cos(Math.PI * (t - (secs - 0.08)) / 0.08) : 1);
  }
  const y = new Float64Array(x); run(y, biquad('hp', 28));
  return y;
}

// ---------- the set ----------
const clips = [];
function add(name, x, secs, meta) { clips.push({ name, pcm: finish(x), secs, ...meta }); }

/** A synthetic engine tone (the old parallel-twin loop at 3000 rpm): the test's yardstick of an engine's low end and pitch. */
export function engineYardstick() {
  return finish(engineLoop({ rpm: 3000, secs: 2, seed: 101, thumpRatio: 1.5, thumpTauRel: 0.3, midGain: 0.6, midRatio: 3.1, noiseGain: 0.5, noiseBand: [300, 1800], noiseTauMs: 2.5, lpHz: 3500, drive: 1.5, mech: 0.03 }));
}

export function build() {
  clips.length = 0;
  add('cy_freewheel', freewheelLoop({ wheelRpm: 180, ticksPerRev: 36, secs: 2, seed: 404 }), 2, { kind: 'ticks', baseWheelRpm: 180, ticksPerWheelRev: 36 });
  add('cy_chain', chainLoop({ cadence: 80, teeth: 44, secs: 3, seed: 505 }), 3, { kind: 'chain', baseCadenceRpm: 80, chainringTeeth: 44 });
  add('tyre_roll', tyreLoop({ secs: 3, seed: 606 }), 3, { kind: 'tyre', baseSpeedMps: 8 });
  add('brake_rub', brakeLoop({ secs: 2, seed: 707 }), 2, { kind: 'brake', baseSpeedMps: 5 });
  add('crash_impact', crashOneShot({ secs: 1.6, seed: 808 }), 1.6, { kind: 'oneShot' });
  return clips;
}

// the recorded engine loops (tools/vehicles/engine-recordings.py writes their table)
export const RECORDINGS = resolve(ROOT, 'tools/vehicles/engine-recordings.out.json');
const recorded = () => Object.fromEntries(JSON.parse(readFileSync(RECORDINGS, 'utf8')).layers.filter((l) => l.name.startsWith('mc_')).map((l) => [l.name, l]));
// sim rpm -> the recordings' rpm: 1250 stays 1250, 9500 (redline) becomes 5384 (the high loop at pitch 1.27)
const REC = { recRpm: 'idleRpm * pow(rpm / idleRpm, rpmExponent)', idleRpm: 1250, rpmExponent: 0.72, pitchClamp: [0.77, 1.3] };

// the rig reads this instead of hard-coding numbers (Resources.Load path TwoWheelAudio/<name>)
export function mapping() {
  const rec = recorded();
  const seconds = Object.fromEntries(clips.map((c) => [c.name, c.secs]));
  const C = (name, o) => ({ file: `${name}.wav`, resourcePath: `TwoWheelAudio/${name}`, seconds: seconds[name], loop: o.kind !== 'oneShot', ...o });
  const R = (name, o) => {
    const r = rec[name];
    if (!r) throw new Error(`${name}: not in ${RECORDINGS} (run tools/vehicles/engine-recordings.py)`);
    return { file: `${name}.ogg`, resourcePath: `TwoWheelAudio/${name}`, seconds: Math.round(r.seconds * 1000) / 1000, loop: true, kind: 'engineLoop', bike: 'motorcycle',
      baseRpm: r.nativeRpm, recorded: `CC0 recording ${r.source.join(', ')} (asset-ledger.json)`, ...o };
  };
  return {
    schema: 'opencity-unity.two-wheel-audio.v1',
    note: 'Generated by tools/vehicles/two-wheel-audio.mjs. Bicycle, tyre, brake and crash clips are CC0 and synthesised; the motorcycle engine loops (mc_engine_*.ogg) are CC0 recordings cut by tools/vehicles/engine-recordings.py at baseRpm (the rpm of the recording). The rig sets AudioSource.pitch from the pitch formula, clamped to the clip pitchClamp and to pitchRange (Unity AudioSource.pitch is limited to -3..3). All gains are linear 0..1 multipliers on top of the clip (the engine loops have equal RMS).',
    sampleRate: RATE, pitchRange: [0.25, 3],
    clips: [
      R('mc_engine_idle', { note: 'idle of a V-twin; fades out as the revs rise',
        pitch: { formula: 'recRpm / baseRpm', ...REC, rpmRange: [1000, 4100] },
        gain: { formula: 'cos(t * pi/2), t = clamp01((recRpm - 1500) / 1400); stop the source below 1000' } }),
      R('mc_engine_low', { pitch: { formula: 'recRpm / baseRpm', ...REC, rpmRange: [1600, 9500] },
        gain: { formula: 'sin(u * pi/2) * cos(v * pi/2), u = clamp01((recRpm - 1500) / 1400), v = clamp01((recRpm - 3600) / 650); in from the idle, out to the high loop' },
        loadGain: { formula: '0.55 + 0.45 * throttle', note: 'on-throttle loops; the overrun loop covers throttle 0' } }),
      R('mc_engine_high', { pitch: { formula: 'recRpm / baseRpm', ...REC, rpmRange: [5400, 9500] },
        gain: { formula: 'sin(v * pi/2), v = clamp01((recRpm - 3600) / 650); stop the source below 5400' },
        loadGain: { formula: '0.55 + 0.45 * throttle' } }),
      R('mc_engine_overrun', { note: 'engine braking: the closed-throttle fall of the same bike; played in addition to the loops above',
        pitch: { formula: 'recRpm / baseRpm', ...REC, rpmRange: [1250, 9500] },
        gain: { formula: '0.6 * (1 - throttle) * smoothstep(1800, 3500, rpm) * (1 - smoothstep(7500, 9500, rpm))', note: 'throttle below 0.15 counts as closed; the on-throttle loops are multiplied by loadGain so they fall to 0.55 when it closes' } }),
      C('cy_freewheel', { kind: 'ticks', bike: 'bicycle', baseWheelRpm: 180, ticksPerWheelRev: 36, ticksPerSecond: 108,
        pitch: { formula: 'wheelRpm / baseWheelRpm', wheelRpm: 'speedMps / (2 pi wheelRadiusM) * 60', pitchClamp: [0.3, 3], note: 'ticks per second scale with the pitch; speed at pitch 3: 3 * 180 rpm = 540 rpm = 19.8 m/s on the 0.35 m wheel' },
        gain: { formula: 'coasting * clamp01(speedMps / 1.5) * 0.7', note: 'coasting = rider not pedalling forwards (the freewheel only ticks while the hub overruns the cranks); fade in 0.15 s' } }),
      C('cy_chain', { kind: 'chain', bike: 'bicycle', baseCadenceRpm: 80, chainringTeeth: 44, toothPassHz: 44 * 80 / 60,
        pitch: { formula: 'cadenceRpm / baseCadenceRpm', pitchClamp: [0.3, 2.5] },
        gain: { formula: 'clamp01(cadenceRpm / 40) * (0.5 + 0.5 * pedalLoad) * 0.35', note: 'pedalLoad 0..1 (pedal force over maxPedalForceN); fades with a 0.2 s smoothing when the rider stops pedalling' } }),
      C('tyre_roll', { kind: 'tyre', bike: 'both', baseSpeedMps: 8,
        pitch: { formula: 'speedMps / baseSpeedMps', pitchClamp: [0.4, 3], note: 'motorcycle above 24 m/s stays at pitch 3 and gets louder instead' },
        gain: { formula: 'pow(clamp01(speedMps / 12), 0.8) * 0.8 * groundContact', note: 'groundContact 0 when both wheels are airborne; wet or rough surfaces may raise it up to 1.0' } }),
      C('brake_rub', { kind: 'brake', bike: 'both', baseSpeedMps: 5,
        pitch: { formula: '0.8 + 0.4 * clamp01(speedMps / 10)' },
        gain: { formula: 'brakeLever * clamp01(speedMps / 2) * 0.6', note: 'bicycle: lever 0..1 on either brake; motorcycle: use only above 0.8 lever as a light pad squeal' } }),
      C('crash_impact', { kind: 'oneShot', bike: 'both', note: 'thud, clank and 0.4 s scrape; trigger on the crash event, no loop',
        pitch: { formula: '0.92 + 0.16 * random01' },
        gain: { formula: 'clamp01(impactSpeedMps / 12) * 0.9 + 0.1' } }),
    ],
  };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  mkdirSync(OUT_DIR, { recursive: true });
  for (const c of build()) { writeFileSync(resolve(OUT_DIR, `${c.name}.wav`), wav(c.pcm)); console.log(`two-wheel-audio: ${c.name}.wav ${c.secs} s`); }
  writeFileSync(resolve(OUT_DIR, 'two-wheel-audio.json'), JSON.stringify(mapping(), null, 2) + '\n');
  console.log('two-wheel-audio: two-wheel-audio.json');
}
