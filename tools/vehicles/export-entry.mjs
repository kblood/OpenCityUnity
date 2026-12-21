#!/usr/bin/env node
// Lane U5e: car entry and exit data for the Unity client. For each slice car this writes
// Assets/OpenCity/Vehicles/Resources/CarEntry/<id>.json from GameSystems export/vehicles/<id>.{anchors,seats,vehicle}.json
// at the commit vehicles.lock.json pins (read with `git show <commit>:<path>`, so the checkout's own HEAD does not matter).
// The values stay in the glTF car frame the browser uses (+Z forward, +Y up, ground y = 0, driver door at -X); the C# side
// converts (CarFrame: Unity car-local = (-x, y, z), Unity yaw degrees = -yaw * Rad2Deg).
//
//   node tools/vehicles/export-entry.mjs --gamesystems <GameSystems checkout> [--check]
//
// --check writes nothing and exits 1 when a committed file differs from a fresh export (or is missing).
// Node built-ins only.
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(fileURLToPath(new URL('../../', import.meta.url)));
const OUT_DIR = join(ROOT, 'Assets/OpenCity/Vehicles/Resources/CarEntry');
const CARS = ['mote_hatch', 'vireo_coupe', 'halden_suv', 'linden_saloon', 'skarv_gt', 'tolvan_box'];
// OpenCity src/game/vehicles/index.js nearestEntry: the seat entry point must be within this many metres (3D) of the player
const ENTRY_RANGE = 2.45;
// a door part without openSeconds opens at the browser's default rate
const DEFAULT_OPEN_SECONDS = 0.9;
const FRAME = 'glTF car frame: +Z forward, +Y up, ground y=0, driver door at -X. Unity car-local = (-x, y, z); Unity yaw deg = -yaw * Rad2Deg.';
// anchors.json seat fields copied into seats[].anchors, in this order (absent ones are left out: rear seats have no
// pedals, only the driver seat has a wheel)
const ANCHOR_FIELDS = ['handle', 'innerHandle', 'sill', 'floor', 'seat', 'roofEdge', 'approach', 'approachYaw', 'exitPoint',
  'hinge', 'hingeAxis', 'openAngle', 'pedals', 'wheel'];
const say = m => console.log(`export-entry: ${m}`);

function args(argv) {
  const a = { gamesystems: process.env.GAMESYSTEMS_DIR, check: false };
  for (let i = 0; i < argv.length; i++) {
    const w = argv[i];
    if (w === '--check') a.check = true;
    else if (w === '--gamesystems') a.gamesystems = argv[++i];
    else if (w.startsWith('--gamesystems=')) a.gamesystems = w.slice('--gamesystems='.length);
    else throw new Error(`unknown argument ${w}`);
  }
  if (!a.gamesystems) throw new Error('needs --gamesystems <GameSystems checkout> (or GAMESYSTEMS_DIR)');
  return a;
}

function show(gs, commit, path) {
  const text = execFileSync('git', ['-C', gs, 'show', `${commit}:${path}`], { windowsHide: true, encoding: 'utf8',
    stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 1 << 26 });
  return JSON.parse(text);
}

function need(cond, what) { if (!cond) throw new Error(what); }
const vec3 = v => Array.isArray(v) && v.length === 3 && v.every(Number.isFinite);

/** One car's entry data from its three GameSystems exports. */
export function carEntry(id, commit, anchors, seats, vehicle) {
  need(anchors.schema === 'gamesystems.vehicle-anchors.v1', `${id}: anchors schema ${anchors.schema}`);
  need(seats.schema === 'gamesystems.vehicle-seats.v1', `${id}: seats schema ${seats.schema}`);
  const parts = vehicle.parts ?? {};
  const doors = Object.entries(parts).filter(([, p]) => p.kind === 'door').map(([doorId, p]) => {
    need(typeof p.node === 'string' && vec3(p.pivot) && vec3(p.axis) && Number.isFinite(p.openAngleRad), `${id}: door ${doorId} is incomplete`);
    return { id: doorId, node: p.node, pivot: p.pivot, axis: p.axis, openAngle: p.openAngleRad,
      openSeconds: Number.isFinite(p.openSeconds) ? p.openSeconds : DEFAULT_OPEN_SECONDS };
  });
  // lane doors-passengers: every hinged part a person on foot opens and shuts (doors, bonnet, rear opening, fuel flap)
  const panels = Object.entries(parts).filter(([, p]) => typeof p.node === 'string' && vec3(p.pivot) && vec3(p.axis) && Number.isFinite(p.openAngleRad))
    .map(([partId, p]) => ({ id: partId, node: p.node, kind: p.kind, side: p.side ?? '', lockable: Boolean(p.lockable), pivot: p.pivot, axis: p.axis,
      openAngle: p.openAngleRad, openSeconds: Number.isFinite(p.openSeconds) ? p.openSeconds : DEFAULT_OPEN_SECONDS }));
  need(Array.isArray(vehicle.dimensionsM) && vehicle.dimensionsM.length === 3, `${id}: dimensionsM`);
  const seatList = seats.seats.map(s => {
    const a = anchors.seats?.[s.id];
    need(a, `${id}: seat ${s.id} has no anchors`);
    need(a.door === s.door, `${id}: seat ${s.id} door ${s.door} vs anchors ${a.door}`);
    const door = parts[s.door];
    need(door && door.kind === 'door', `${id}: seat ${s.id} door ${s.door} is not a door part`);
    for (const k of ['handle', 'innerHandle', 'sill', 'floor', 'seat', 'roofEdge', 'approach', 'exitPoint', 'hinge', 'hingeAxis']) need(vec3(a[k]), `${id}: ${s.id}.${k}`);
    need(Number.isFinite(a.approachYaw) && Number.isFinite(a.openAngle), `${id}: ${s.id} approachYaw / openAngle`);
    need(Math.sign(a.openAngle) === Math.sign(door.openAngleRad), `${id}: ${s.id} openAngle sign differs from ${s.door}`);
    const out = {};
    for (const k of ANCHOR_FIELDS) if (a[k] !== undefined) out[k] = a[k];
    return { id: s.id, role: a.role, door: s.door, node: door.node, side: a.side, position: s.position, quaternion: s.quaternion,
      entry: s.entry, exit: s.exit, anchors: out };
  });
  const base = `export/vehicles/${id}`;
  return {
    schema: 'opencity-unity.car-entry.v1',
    id,
    frame: FRAME,
    source: { repo: 'kblood/GameSystems', commit, files: [`${base}.anchors.json`, `${base}.seats.json`, `${base}.vehicle.json`], licence: 'MIT' },
    entryRange: ENTRY_RANGE,
    doorMounted: anchors.doorMounted ?? ['handle', 'innerHandle'],
    doors,
    dimensionsM: vehicle.dimensionsM,
    panels,
    seats: seatList,
  };
}

function main() {
  const a = args(process.argv.slice(2));
  const gs = resolve(a.gamesystems);
  const lock = JSON.parse(readFileSync(join(ROOT, 'vehicles.lock.json'), 'utf8'));
  const commit = lock.commit;
  need(/^[0-9a-f]{40}$/.test(commit ?? ''), 'vehicles.lock.json has no commit');
  if (!a.check) mkdirSync(OUT_DIR, { recursive: true });
  let differ = 0;
  for (const id of CARS) {
    const base = `export/vehicles/${id}`;
    const data = carEntry(id, commit, show(gs, commit, `${base}.anchors.json`), show(gs, commit, `${base}.seats.json`),
      show(gs, commit, `${base}.vehicle.json`));
    const text = `${JSON.stringify(data, null, 2)}\n`;
    const path = join(OUT_DIR, `${id}.json`);
    if (a.check) {
      const same = existsSync(path) && readFileSync(path, 'utf8').replace(/\r\n/g, '\n') === text;
      if (!same) { differ++; say(`${id}.json differs from a fresh export at ${commit.slice(0, 10)}`); }
      continue;
    }
    writeFileSync(path, text);
    say(`wrote ${path} (${data.doors.length} doors, ${data.panels.length} panels, ${data.seats.length} seats)`);
  }
  if (a.check) {
    if (differ) { say(`${differ} file(s) differ; run without --check to rewrite`); process.exit(1); }
    say(`all ${CARS.length} files match GameSystems ${commit.slice(0, 10)}`);
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try { main(); } catch (e) { console.error(`export-entry: FAIL ${e.message}`); process.exit(1); }
}
