#!/usr/bin/env node
// RETIRED for the game (2026-12-16): the cars' engine is real CC0 recordings now (tools/vehicles/engine-recordings.py ->
// Resources/CarAudio/car_*.ogg, CarEngineAudio.cs); the owner found three sines did not sound like a motor. This file keeps the
// shared WAV writer (two-wheel-audio.mjs) and the old synthesis as the reference the comparison draws
// (docs/evidence/engine-audio/), written to a path given on the command line, never into Assets/.
// Was (U5): the engine loop of the Unity cars, generated (CC0, no recording): the browser build's own synthesis
// (OpenCity src/game/sound/city.js and its engine buffer: sin(2 pi 30 t) + .55 sin(2 pi 60 t) + .36 cos(2 pi 120 t) over 1 s, x 0.46, played at
// rate clamp(rpm / 820, .8, 7)), four times higher: Unity's AudioSource pitch stops at 3, so the clip's fundamental is 120 Hz and
// the car plays it at rate / 4 (0.2 .. 1.75). 1 s of whole cycles loops without a seam.
//   node tools/vehicles/engine-audio.mjs <out.wav>   ->  the old engine-loop.wav (48 kHz, 16-bit mono)
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const RATE = 48000, BASE_HZ = 120, SCALE = 4;

export function engineSamples() {
  const n = RATE, out = new Int16Array(n);
  for (let i = 0; i < n; i++) {
    const t = i / RATE;
    const v = (Math.sin(2 * Math.PI * BASE_HZ * t) + 0.55 * Math.sin(2 * Math.PI * 2 * BASE_HZ * t) + 0.36 * Math.cos(2 * Math.PI * 4 * BASE_HZ * t)) * 0.46;
    out[i] = Math.round(Math.max(-1, Math.min(1, v)) * 32767);
  }
  return out;
}

export function wav(samples) {
  const data = Buffer.from(samples.buffer, samples.byteOffset, samples.byteLength);
  const h = Buffer.alloc(44);
  h.write('RIFF', 0); h.writeUInt32LE(36 + data.length, 4); h.write('WAVE', 8); h.write('fmt ', 12);
  h.writeUInt32LE(16, 16); h.writeUInt16LE(1, 20); h.writeUInt16LE(1, 22); h.writeUInt32LE(RATE, 24);
  h.writeUInt32LE(RATE * 2, 28); h.writeUInt16LE(2, 32); h.writeUInt16LE(16, 34); h.write('data', 36); h.writeUInt32LE(data.length, 40);
  return Buffer.concat([h, data]);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const OUT = process.argv[2] ? resolve(process.argv[2]) : null;
  if (!OUT || OUT.includes('Assets')) { console.error('usage: node tools/vehicles/engine-audio.mjs <out.wav> (not under Assets/)'); process.exit(2); }
  mkdirSync(dirname(OUT), { recursive: true });
  writeFileSync(OUT, wav(engineSamples()));
  console.log(`engine-audio: wrote ${OUT}`);
}
