// node --test tools/tests/two-wheel-audio.test.mjs: a bicycle sounds like a bicycle (no Unity, no GPU).
// The owner heard a motor on the bicycle (2026-12-15): cy_chain was a 24-harmonic buzz at the tooth-pass rate, the same spectrum
// as the car's engine loop. A bicycle's loops are noise: chain ticks, freewheel ticks, tyre roll, brake rub.
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { OUT_DIR, build, engineYardstick, mapping } from '../vehicles/two-wheel-audio.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const RATE = 48000;

/** Share of a clip's power below hz (one Hann-windowed 4096-sample DFT). */
function lowShare(pcm, hz) {
  const N = 4096, x = Float64Array.from(pcm.subarray(0, N), (v) => v / 32768);
  let low = 0, all = 0;
  for (let k = 1; k < N / 2; k++) {
    let re = 0, im = 0; const w = 2 * Math.PI * k / N;
    for (let i = 0; i < N; i++) { const h = 0.5 - 0.5 * Math.cos(2 * Math.PI * i / N); re += x[i] * h * Math.cos(w * i); im -= x[i] * h * Math.sin(w * i); }
    const p = re * re + im * im; all += p; if (k * RATE / N < hz) low += p;
  }
  return low / all;
}

/** Strongest normalised autocorrelation for a 20 to 500 Hz period: how much the clip is a pitched tone (an engine is ~1). */
function periodicity(pcm) {
  const n = RATE / 2, x = Float64Array.from(pcm.subarray(0, n), (v) => v / 32768);
  let e = 0; for (const v of x) e += v * v;
  let best = 0;
  for (let lag = RATE / 500; lag <= RATE / 20; lag++) { let s = 0; for (let i = 0; i + lag < n; i++) s += x[i] * x[i + lag]; best = Math.max(best, s / e); }
  return best;
}

const clips = build();
const table = mapping();
const bicycle = table.clips.filter((c) => c.bike === 'bicycle' || c.bike === 'both').map((c) => c.file.replace(/\.(wav|ogg)$/, ''));

test('two-wheel audio: the bicycle hears only chain, freewheel, tyre, brake and the crash', () => {
  assert.deepEqual(bicycle.sort(), ['brake_rub', 'crash_impact', 'cy_chain', 'cy_freewheel', 'tyre_roll']);
  for (const c of table.clips) if (c.kind === 'engineLoop') assert.equal(c.bike, 'motorcycle', c.file);
});

test('two-wheel audio: no bicycle loop has an engine\'s low end or pitch', () => {
  const engine = engineYardstick(); // the motorcycle's loops are recordings now (.ogg); the old synthetic twin is the yardstick
  assert.ok(lowShare(engine, 400) > 0.8 && periodicity(engine) > 0.8, 'the measure tells an engine');
  for (const name of ['cy_chain', 'cy_freewheel', 'tyre_roll', 'brake_rub']) {
    const c = clips.find((k) => k.name === name);
    const low = lowShare(c.pcm, 400);
    assert.ok(low < 0.1, `${name}: ${(low * 100).toFixed(0)} % of its power under 400 Hz`);
    if (name !== 'brake_rub') { const p = periodicity(c.pcm); assert.ok(p < 0.3, `${name}: periodicity ${p.toFixed(2)}, a tone`); } // brake squeal may ring
  }
});

test('two-wheel audio: the motorcycle engine is the recorded loops, each within -23..+30 % of its recorded speed', () => {
  const engine = table.clips.filter((c) => c.kind === 'engineLoop');
  assert.deepEqual(engine.map((c) => c.file).sort(), ['mc_engine_high.ogg', 'mc_engine_idle.ogg', 'mc_engine_low.ogg', 'mc_engine_overrun.ogg']);
  for (const c of engine) {
    assert.ok(existsSync(join(OUT_DIR, c.file)), c.file);
    assert.deepEqual(c.pitch.pitchClamp, [0.77, 1.3], c.file);
  }
});

test('two-wheel audio: the committed table is the generator\'s', () => {
  const committed = JSON.parse(readFileSync(join(OUT_DIR, 'two-wheel-audio.json'), 'utf8'));
  assert.deepEqual(committed, JSON.parse(JSON.stringify(table)), 'run node tools/vehicles/two-wheel-audio.mjs');
});
